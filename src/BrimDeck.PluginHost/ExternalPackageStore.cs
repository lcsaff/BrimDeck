using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.PluginSdk;

namespace BrimDeck.PluginHost;

public sealed record ExternalPackagePreview(PluginSdk.PluginManifest Manifest, string Digest, string Source);
public sealed record ExternalPackageRecord(PluginSdk.PluginManifest Manifest, string Digest, string Source, bool Enabled = true)
{
    public string? Pending { get; init; }
    public string? Stage { get; init; }
    public bool ClearData { get; init; }
    public ExternalPackageRecord? Previous { get; init; }
    public JsonNode? PreviousSettings { get; init; }
    public JsonNode? CandidateSettings { get; init; }
    public JsonNode? PreviousCredentials { get; init; }
    public JsonNode? CandidateCredentials { get; init; }
}

// The external index is separate from the trusted, embedded official catalog. All disk
// operations stay beneath this root. The desktop serializes runtime and store operations.
public sealed partial class ExternalPackageStore
{
    private readonly string _root;
    private readonly HashSet<string> _reservedIds, _reservedContributions;
    private readonly Action<string>? _checkpoint;
    private readonly object _gate = new();
    private Dictionary<string, ExternalPackageRecord> _index;
    private string Journal => Path.Combine(_root, "index.json");

    public ExternalPackageStore(string directory, IEnumerable<string>? reservedIds = null,
        IEnumerable<string>? reservedContributions = null, Action<string>? checkpoint = null)
    {
        _root = Path.GetFullPath(directory);
        _reservedIds = new(reservedIds ?? [], StringComparer.Ordinal);
        _reservedContributions = new(reservedContributions ?? [], StringComparer.Ordinal);
        _checkpoint = checkpoint;
        CheckPath(_root); CheckPath(Journal);
        _index = File.Exists(Journal) ? JsonSerializer.Deserialize<Dictionary<string, ExternalPackageRecord>>(File.ReadAllBytes(Journal), PluginJson.Options)
            ?? throw new InvalidDataException("External package index is empty.") : new(StringComparer.Ordinal);
        foreach (var (id, record) in _index)
        {
            PluginSdk.PluginManifest.ValidateId(id);
            record.Manifest.Validate();
            if (record.Manifest.Id != id) throw new InvalidDataException("Package index owner mismatch.");
            ValidateDigest(record.Digest);
            if (record.Previous is { } previous) { previous.Manifest.Validate(); ValidateDigest(previous.Digest); if (previous.Manifest.Id != id) throw new InvalidDataException("Invalid rollback owner."); }
        }
        foreach (var id in _index.Keys.ToArray()) Recover(id);
        var staging = Path.Combine(_root, "staging"); CheckPath(staging);
        if (Directory.Exists(staging))
        {
            var referenced = _index.Values.Select(record => record.Stage).Where(name => name is not null).ToHashSet(StringComparer.Ordinal);
            foreach (var orphan in Directory.EnumerateDirectories(staging).ToArray())
                if (!referenced.Contains(Path.GetFileName(orphan))) Delete(orphan);
        }
    }

    public IReadOnlyList<ExternalPackageRecord> Packages { get { lock (_gate) return _index.Values.Select(Visible).ToArray(); } }
    private static ExternalPackageRecord Visible(ExternalPackageRecord record) => record.Pending is "update-staged" or "candidate-validated" && record.Previous is { } previous ? previous : record;
    public ExternalPackagePreview Preview(string archive)
    {
        var bytes = ReadArchive(archive);
        return new(PackageArchive.Preview(bytes), Convert.ToHexStringLower(SHA256.HashData(bytes)), Path.GetFullPath(archive));
    }

    public ExternalPackageRecord Import(string archive, string expectedDigest)
    {
        lock (_gate)
        {
            var verified = ReadVerified(archive, expectedDigest);
            var manifest = verified.Manifest;
            ValidateOwnership(manifest);
            if (_index.TryGetValue(manifest.Id, out var existing))
            {
                if (existing.Manifest.Version == manifest.Version)
                {
                    if (existing.Digest != verified.Digest) throw new PluginException("version-content-conflict", "This version was already installed with different bytes.");
                    VerifyDirectory(existing); return existing;
                }
                throw new PluginException("update-required", "Use the transactional update operation for an installed ID.");
            }
            var record = Stage(verified, archive);
            _checkpoint?.Invoke("staged");
            Save(manifest.Id, record with { Pending = "install" });
            _checkpoint?.Invoke("journaled");
            Recover(manifest.Id);
            _checkpoint?.Invoke("committed");
            return _index[manifest.Id];
        }
    }

    public void SetEnabled(string id, bool enabled)
    {
        lock (_gate) { var record = Require(id); Save(id, record with { Enabled = enabled }); }
    }

    public string PackageDirectory(string id)
        => PackageDirectory(id, out _);

    public string PackageDirectory(string id, out PluginSdk.PluginManifest manifest)
    {
        lock (_gate)
        {
            var record = Visible(Require(id));
            manifest = VerifyDirectory(record);
            return VersionDirectory(record);
        }
    }

    public void BeginRemoval(string id, bool clearData)
    { lock (_gate) { var record = Require(id); Save(id, record with { Pending = "remove", ClearData = record.ClearData || clearData }); } }

    public void Remove(string id, bool clearData, Action<string> clear)
    {
        lock (_gate)
        {
            BeginRemoval(id, clearData);
            FinishRemoval(id, clear);
        }
    }

    public void FinishRemoval(string id, Action<string> clear)
    {
        lock (_gate)
        {
            var record = Require(id);
            if (record.Pending != "remove") return;
            Delete(Path.Combine(_root, "versions", id));
            if (record.ClearData) clear(id);
            Save(id, null);
        }
    }

    private ExternalPackageRecord Stage(VerifiedPackage package, string source)
    {
        var stageName = Guid.NewGuid().ToString("N");
        var stage = Path.Combine(_root, "staging", stageName);
        CheckPath(stage); Directory.CreateDirectory(stage);
        try
        {
            using var input = new MemoryStream(package.Bytes, false);
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            foreach (var entry in zip.Entries)
            {
                var target = Path.Combine(stage, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                CheckPath(target); Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var from = entry.Open(); using var to = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                from.CopyTo(to); to.Flush(true);
            }
            return new(package.Manifest, package.Digest, Path.GetFullPath(source)) { Stage = stageName };
        }
        catch { Delete(stage); throw; }
    }

    private void Recover(string id)
    {
        var record = Require(id);
        if (record.Pending == "install")
        {
            var target = VersionDirectory(record);
            CheckPath(target);
            if (record.Stage is not { Length: 32 } name || !Guid.TryParseExact(name, "N", out _)) throw new InvalidDataException("Invalid staging path.");
            var stage = Path.Combine(_root, "staging", name);
            CheckPath(stage);
            if (!Directory.Exists(target))
            {
                VerifyDirectory(record, stage);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!); Directory.Move(stage, target);
            }
            VerifyDirectory(record, target);
            Save(id, record with { Pending = null, Stage = null });
        }
        // Removal is resumed by the desktop after its scoped data service is available.
    }

    private void ValidateOwnership(PluginSdk.PluginManifest manifest)
    {
        if (manifest.Id.StartsWith("brimdeck.", StringComparison.Ordinal) || _reservedIds.Contains(manifest.Id))
            throw new PluginException("reserved-id", "Official package IDs are reserved.");
        var contributions = _index.Values.Where(p => p.Manifest.Id != manifest.Id).SelectMany(p => p.Manifest.Contributions.Select(c => c.Id)).ToHashSet(StringComparer.Ordinal);
        if (manifest.Contributions.Any(c => _reservedContributions.Contains(c.Id) || contributions.Contains(c.Id)))
            throw new PluginException("contribution-conflict", "A contribution ID is already owned by another package.");
    }

    private VerifiedPackage ReadVerified(string archive, string expectedDigest)
    {
        var bytes = ReadArchive(archive);
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != expectedDigest) throw new PluginException("preview-changed", "The package changed after preview. Select it again.");
        return PackageArchive.Verify(bytes);
    }

    private static byte[] ReadArchive(string archive)
    {
        using var input = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > PluginLimits.PackageBytes) throw new PluginException("package-too-large", "Package exceeds 128 MiB.");
        var bytes = new byte[checked((int)input.Length)]; input.ReadExactly(bytes); return bytes;
    }

    private PluginSdk.PluginManifest VerifyDirectory(ExternalPackageRecord record, string? directory = null)
    {
        directory ??= VersionDirectory(record); CheckPath(directory);
        var manifestPath = Path.Combine(directory, "plugin.json"); CheckPath(manifestPath);
        var stored = PluginSdk.PluginManifest.Parse(File.ReadAllBytes(manifestPath));
        // An older host omitted optional navigation icons when it wrote the index.
        // It still extracted the original manifest from the archive without rewriting it.
        var indexed = record.Manifest;
        var forComparison = stored;
        if (stored.Contributions.Length == indexed.Contributions.Length)
        {
            forComparison = stored with
            {
                Contributions = stored.Contributions.Select((item, i) => indexed.Contributions[i].NavigationIcon is null
                    ? item with { NavigationIcon = null }
                    : item).ToArray()
            };
        }
        if (!JsonSerializer.SerializeToUtf8Bytes(forComparison, PluginJson.Options).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(indexed, PluginJson.Options)))
            throw new PluginException("inventory-mismatch", "Installed manifest changed.");
        foreach (var (relative, file) in record.Manifest.Files)
        {
            var path = Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar)); CheckPath(path);
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length != file.Length || Convert.ToHexStringLower(SHA256.HashData(input)) != file.Sha256)
                throw new PluginException("digest-mismatch", "Installed payload changed.");
        }
        var actual = EnumerateFiles(directory).Select(file => Path.GetRelativePath(directory, file).Replace('\\', '/')).ToArray();
        if (actual.Length != record.Manifest.Files.Count + 1 || actual.Any(path => path != "plugin.json" && !record.Manifest.Files.ContainsKey(path)))
            throw new PluginException("inventory-mismatch", "Installed package contains unlisted files.");
        return stored;
    }

    private IEnumerable<string> EnumerateFiles(string directory)
    {
        CheckPath(directory);
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            CheckPath(path);
            if (Directory.Exists(path)) { foreach (var child in EnumerateFiles(path)) yield return child; }
            else yield return path;
        }
    }

    private string VersionDirectory(ExternalPackageRecord record) => Path.Combine(_root, "versions", record.Manifest.Id, record.Manifest.Version + "-" + record.Digest);
    private ExternalPackageRecord Require(string id) => _index.TryGetValue(id, out var record) ? record : throw new KeyNotFoundException("Unknown external package: " + id);
    private static void ValidateDigest(string digest)
    { if (digest.Length != 64 || digest.Any(c => !char.IsAsciiHexDigitLower(c))) throw new InvalidDataException("Invalid content digest."); }

    private void Save(string id, ExternalPackageRecord? record)
    {
        CheckPath(_root); CheckPath(Journal); CheckPath(Journal + ".tmp"); Directory.CreateDirectory(_root);
        var next = new Dictionary<string, ExternalPackageRecord>(_index, StringComparer.Ordinal);
        if (record is null) next.Remove(id); else next[id] = record;
        using (var output = new FileStream(Journal + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        { JsonSerializer.Serialize(output, next, PluginJson.Options); output.Flush(true); }
        File.Move(Journal + ".tmp", Journal, true); _index = next;
    }

    private void CheckPath(string path)
    {
        var full = Path.GetFullPath(path);
        if (!full.Equals(_root, StringComparison.OrdinalIgnoreCase) && !full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new PluginException("invalid-path", "Path escapes the external package store.");
        for (string? current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            try { if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new PluginException("invalid-path", "Package store contains a reparse point."); }
            catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { }
        }
    }

    private void Delete(string path)
    {
        CheckPath(path);
        if (!Directory.Exists(path)) return;
        // Validate every descendant before recursive deletion; never follow directory links.
        _ = EnumerateFiles(path).ToArray(); Directory.Delete(path, true);
    }
}
