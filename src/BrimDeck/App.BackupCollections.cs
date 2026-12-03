using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.PluginContracts;

namespace BrimDeck;

public partial class App
{
    private IEnumerable<PluginBackupFiles> BackupFileSets => OfficialCatalog.Values.SelectMany(p => p.Plugin?.BackupFiles ?? []);

    private string BackupFileRoot(PluginBackupFiles spec)
    {
        if (!BackupFiles.SafeName(spec.DataFolder)) throw new InvalidDataException("Invalid backup data directory.");
        return Path.Combine(Store.DirectoryPath, spec.DataFolder);
    }

    private Dictionary<string, byte[]> ExportPluginFiles()
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var spec in BackupFileSets)
            foreach (var (path, bytes) in BackupFiles.Read(spec, BackupFileRoot(spec), Settings))
                files.Add(spec.ArchiveFolder + "/" + path, bytes);
        return files;
    }

    private string CollectionFile(PluginBackupCollection spec)
    {
        if (!ConfigBackup.ValidCollectionEntry(spec.Entry) || spec.DataFile != Path.GetFileName(spec.DataFile)
            || string.IsNullOrWhiteSpace(spec.Key) || !spec.DataFile.EndsWith(".json", StringComparison.Ordinal)
            || spec.DataFile.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("Invalid package backup collection.");
        return Path.Combine(Store.DirectoryPath, spec.DataFile);
    }

    private static JsonArray ReadCollectionFile(string path)
    {
        if (!File.Exists(path)) return [];
        using var stream = File.OpenRead(path);
        if (stream.Length > 16L << 20) throw new InvalidDataException("Backup collection is too large.");
        return JsonNode.Parse(stream) as JsonArray ?? throw new InvalidDataException("Expected a backup collection.");
    }

    private static JsonArray Overlay(JsonArray saved, JsonArray restored, string key)
    {
        if (restored.Count == 0) return saved;
        var rows = new Dictionary<string, JsonNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in saved.Concat(restored))
            if (row is JsonObject item && item[key] is System.Text.Json.Nodes.JsonValue value &&
                value.TryGetValue<string>(out var id) && !string.IsNullOrWhiteSpace(id)) rows[id] = row;
        return new JsonArray(rows.Values.Select(row => row.DeepClone()).ToArray());
    }

    private Dictionary<string, JsonArray> ExportPluginCollections()
    {
        var collections = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        foreach (var (id, package) in OfficialCatalog)
            foreach (var spec in package.Plugin?.BackupCollections ?? [])
            {
                var path = CollectionFile(spec);
                var backup = Plugins?.GetPackageProvider<IPluginBackupCollections>(id);
                var saved = backup?.ExportRows(spec.Entry) ?? ReadCollectionFile(path);
                collections.Add(spec.Entry, Overlay(saved, ReadCollectionFile(path + ".restore"), spec.Key));
            }
        return collections;
    }

    private void RestorePluginCollections(IReadOnlyDictionary<string, JsonArray> collections, List<ImportNote> notes)
    {
        foreach (var (id, package) in OfficialCatalog)
            foreach (var spec in package.Plugin?.BackupCollections ?? [])
            {
                if (!collections.TryGetValue(spec.Entry, out var rows) || rows.Count == 0) continue;
                try
                {
                    string pending = CollectionFile(spec) + ".restore";
                    var merged = Overlay(ReadCollectionFile(pending), rows, spec.Key);
                    string text = merged.ToJsonString();
                    if (System.Text.Encoding.UTF8.GetByteCount(text) > 16L << 20) throw new InvalidDataException("Backup collection is too large.");
                    File.WriteAllText(pending + ".tmp", text);
                    File.Move(pending + ".tmp", pending, true);
                    if (Plugins?.GetPackageProvider<IPluginBackupCollections>(id) is { } backup)
                        ImportPending(backup, spec, pending);
                }
                catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException or InvalidDataException)
                {
                    LogDesktopFailure(error);
                    notes.Add(new(Loc.T("插件数据未导入", "Plugin data could not be imported"), [id, spec.Entry, error.Message]));
                }
            }
    }

    private void ReplayPluginCollections(string id, IPluginBackupCollections backup)
    {
        foreach (var spec in OfficialCatalog.GetValueOrDefault(id)?.Plugin?.BackupCollections ?? [])
            ImportPending(backup, spec, CollectionFile(spec) + ".restore");
    }

    private static void ImportPending(IPluginBackupCollections backup, PluginBackupCollection spec, string path)
    {
        if (!File.Exists(path)) return;
        backup.ImportRows(spec.Entry, ReadCollectionFile(path));
        File.Delete(path);
    }
}
