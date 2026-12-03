using System.IO.Compression;
using System.Text.Json;

namespace BrimDeck.PluginHost;

public enum PackageState { Installed, NotInstalled, Removed, Missing, Invalid, Pending }
public sealed record PackageStatus(string Id, PackageState State, string? Error = null, bool Removing = false);

// The caller serializes operations with runtime changes. The journal lives on the
// active package volume so staging and removal use directory renames.
public sealed class PluginPackageStore(string directory, string source, IReadOnlyDictionary<string, OfficialPackage> catalog)
{
    private enum Operation { None, Install, Remove }
    private sealed record Selection(string? Digest = null, bool Removed = false, Operation Pending = Operation.None, bool ClearData = false);
    private readonly Dictionary<string, Selection> _selections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PackageStatus> _statuses = new(StringComparer.Ordinal);
    private string Active => Path.Combine(directory, "plugins");
    private string Journal => Path.Combine(directory, "packages.json");
    private string Staging => Path.Combine(directory, "staged");
    private string Trash => Path.Combine(directory, "removed");
    private bool _loaded;

    public IReadOnlyList<PackageStatus> Status => catalog.Keys.Select(id =>
        _statuses.GetValueOrDefault(id) ?? new(id, PackageState.NotInstalled)).ToArray();

    public PackageDiscovery Initialize(Action<string> clearData)
    {
        var plugins = new List<PluginDefinition>();
        if (!_loaded)
        {
            try
            {
                CheckContainer(directory);
                CheckContainer(Journal);
                using var journal = File.OpenRead(Journal);
                var selections = JsonSerializer.Deserialize<Dictionary<string, Selection>>(journal)
                    ?? throw new InvalidDataException("Missing package selections.");
                foreach (var selection in selections) _selections.Add(selection.Key, selection.Value);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception error) when (PackageError(error))
            {
                return new(plugins, catalog.Keys.ToDictionary(id => id, id =>
                {
                    _statuses[id] = new(id, PackageState.Invalid, error.Message);
                    return error.Message;
                }, StringComparer.Ordinal));
            }
            _loaded = true;
        }
        foreach (var (id, release) in catalog)
        {
            try
            {
                var selection = _selections.GetValueOrDefault(id);
                if (selection?.Pending == Operation.Remove) FinishRemoval(id, clearData);
                else if (selection?.Removed == true) _statuses[id] = new(id, PackageState.Removed);
                else if (selection?.Pending == Operation.Install || selection?.Digest != release.Digest)
                {
                    if (selection?.Pending == Operation.Install && selection.Digest == release.Digest)
                        plugins.Add(Install(id));
                    else if (SourceExists(id)) plugins.Add(Install(id));
                    else _statuses[id] = new(id, selection is null ? PackageState.NotInstalled : PackageState.Missing);
                }
                else
                {
                    plugins.Add(OfficialPackages.ReadDefinition(Active, id, release));
                    _statuses[id] = new(id, PackageState.Installed);
                }
            }
            catch (Exception error) when (PackageError(error)) { RecordError(id, error); }
        }
        return new(plugins, Status.Where(s => s.Error != null).ToDictionary(s => s.Id, s => s.Error!, StringComparer.Ordinal));
    }

    public PluginDefinition Install(string id, string? portableArchive = null)
    {
        var release = RequireLoaded(id);
        var selection = _selections.GetValueOrDefault(id);
        if (selection?.Pending == Operation.Remove) throw new InvalidOperationException("Finish removing this package before reinstalling it.");
        if (selection?.Pending == Operation.Install && selection.Digest == release.Digest)
        {
            try { return FinishInstallation(id, release); }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or
                EndOfStreamException or InvalidDataException or JsonException)
            {
                // A crash can leave a missing or damaged payload. Keep the intent and restage from trusted media.
            }
        }
        CheckContainer(directory);
        CheckContainer(Staging);
        var stage = Path.Combine(Staging, id);
        Delete(stage);
        if (portableArchive is null)
            OfficialPackages.Stage(stage, id, release, relative => OfficialPackages.OpenFile(source, id, relative));
        else
        {
            using var zip = ZipFile.OpenRead(portableArchive);
            string suffix = $"plugins/{id}/manifest.json";
            var candidates = zip.Entries.Where(entry => entry.FullName == "manifest.json" || entry.FullName == suffix ||
                entry.FullName.EndsWith("/" + suffix, StringComparison.Ordinal)).Take(2).ToArray();
            if (candidates.Length != 1) throw new InvalidDataException($"Expected one manifest for {id} in the archive.");
            var name = candidates[0].FullName;
            string prefix = name[..^"manifest.json".Length];
            OfficialPackages.Stage(stage, id, release, relative => (zip.GetEntry(prefix + relative)
                ?? throw new InvalidDataException($"Missing package file: {relative}")).Open());
        }
        Save(id, new(release.Digest, Pending: Operation.Install));
        return FinishInstallation(id, release, stagedVerified: true);
    }

    private PluginDefinition FinishInstallation(string id, OfficialPackage release, bool stagedVerified = false)
    {
        CheckContainer(directory);
        CheckContainer(Staging);
        CheckContainer(Active);
        CheckContainer(Trash);
        var active = Path.Combine(Active, id);
        var stage = Path.Combine(Staging, id);
        var trash = Path.Combine(Trash, id);
        if (Directory.Exists(stage))
        {
            if (!stagedVerified) OfficialPackages.ReadDefinition(Staging, id, release);
            Directory.CreateDirectory(Active);
            MoveAside(active, trash);
            Directory.Move(stage, active);
        }
        var definition = OfficialPackages.ReadDefinition(Active, id, release);
        Delete(trash);
        Save(id, new(release.Digest));
        _statuses[id] = new(id, PackageState.Installed);
        return definition;
    }

    public void BeginRemoval(string id, bool clearData)
    {
        RequireLoaded(id);
        var selection = _selections.GetValueOrDefault(id) ?? new();
        Save(id, selection with { Pending = Operation.Remove, ClearData = selection.ClearData || clearData });
        _statuses[id] = new(id, PackageState.Pending, Removing: true);
    }

    public void FinishRemoval(string id, Action<string> clearData)
    {
        RequireLoaded(id);
        var selection = _selections.GetValueOrDefault(id);
        if (selection?.Pending != Operation.Remove) return;
        CheckContainer(directory);
        CheckContainer(Staging);
        CheckContainer(Active);
        CheckContainer(Trash);
        Delete(Path.Combine(Staging, id));
        var trash = Path.Combine(Trash, id);
        MoveAside(Path.Combine(Active, id), trash);
        Delete(trash);
        if (selection.ClearData)
        {
            clearData(id);
            Save(id, selection with { ClearData = false });
        }
        Save(id, new(Removed: true));
        _statuses[id] = new(id, PackageState.Removed);
    }

    public void RecordError(string id, Exception error)
    {
        var selection = _selections.GetValueOrDefault(id);
        var state = selection?.Pending is Operation.Install or Operation.Remove ? PackageState.Pending
            : error is FileNotFoundException or DirectoryNotFoundException
                ? selection?.Digest is null ? PackageState.NotInstalled : PackageState.Missing
                : PackageState.Invalid;
        _statuses[id] = new(id, state, error.Message, Removing: selection?.Pending == Operation.Remove);
    }

    public bool RemovalPending(string id) => _selections.GetValueOrDefault(id)?.Pending == Operation.Remove;

    private OfficialPackage RequireLoaded(string id)
    {
        if (!_loaded) throw new InvalidOperationException("Package selections could not be read.");
        if (!catalog.TryGetValue(id, out var release)) throw new KeyNotFoundException($"Unknown official package: {id}");
        if (id != Path.GetFileName(id) || id is "." or ".." || id.Contains(':') || id.Contains('\\'))
            throw new InvalidDataException($"Invalid package ID: {id}");
        return release;
    }

    private void Save(string id, Selection next)
    {
        Directory.CreateDirectory(directory);
        var draft = new Dictionary<string, Selection>(_selections, StringComparer.Ordinal) { [id] = next };
        var temporary = Journal + ".tmp";
        CheckContainer(temporary);
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(stream, draft);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, Journal, overwrite: true);
        _selections[id] = next;
    }

    private static void MoveAside(string active, string trash)
    {
        if (!Directory.Exists(active)) return;
        Delete(trash);
        Directory.CreateDirectory(Path.GetDirectoryName(trash)!);
        Directory.Move(active, trash);
    }

    private static void Delete(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (DirectoryNotFoundException) { }
    }

    private static void CheckContainer(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Unsupported link in package storage: {path}");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    private bool SourceExists(string id)
    {
        try { return (File.GetAttributes(Path.Combine(source, id)) & FileAttributes.Directory) != 0; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static bool PackageError(Exception e) =>
        e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException or InvalidOperationException;
}
