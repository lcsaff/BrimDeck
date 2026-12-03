using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// Exporting and importing the settings (ConfigBackup). An import replaces the settings, adds the file's themes, sounds and prices
// to those here, writes its API keys, and first saves what it replaces in a backup of its own, which imports back the same way
// (the mailboxes' codes and sign-ins with it).
public partial class App
{
    // The API keys entered by hand that an export can carry: the rows that saved one and whose key this account can read.
    internal IReadOnlyDictionary<Guid, string> ReadKeys()
    {
        var keys = new Dictionary<Guid, string>();
        foreach (var entry in OfficialCatalog.Values.SelectMany(p => PackageCredentials.Entries(p.Plugin, Settings)))
            if (entry.Exportable && ReadKey(entry.Id) is { Length: > 0 } key) keys[entry.Id] = key;
        return keys;
    }

    private string? ReadKey(Guid id)
    {
        try { return Secrets.Read(id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException or FormatException) { return null; }
    }

    internal BackupContent ExportContent(bool themes, bool sounds, bool prices, bool keys, bool beforeImport = false)
    {
        FinishWriting();
        Profiles.Keep(Settings);
        var manifest = new BackupManifest { Version = DesktopVersion.Split('+')[0], Exported = DateTimeOffset.Now, Computer = Environment.MachineName, BeforeImport = beforeImport };
        byte[]? secrets = null;
        // The backup made before an import keeps the key file as it is, still encrypted for this Windows account.
        if (beforeImport)
        {
            var file = Path.Combine(Store.DirectoryPath, "secrets.dat");
            try { if (File.Exists(file)) secrets = File.ReadAllBytes(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return new BackupContent(manifest, ConfigBackup.SettingsText(Settings, DesktopVersion),
            themes ? ConfigBackup.ReadThemes(PanelTheme.Folder) : new Dictionary<string, byte[]>(),
            null, keys ? ReadKeys() : null, secrets)
            { Collections = prices ? ExportPluginCollections() : new Dictionary<string, System.Text.Json.Nodes.JsonArray>(),
              Files = sounds ? ExportPluginFiles() : new Dictionary<string, byte[]>() };
    }

    internal static void WritePackage(string path, BackupContent content)
    {
        var temporary = path + ".tmp";
        using (var stream = File.Create(temporary)) ConfigBackup.Write(stream, content);
        File.Move(temporary, path, true);
    }

    // Reads a package. The keys of a backup made before an import (its source rows' and its mailboxes') are opened with this Windows
    // account; those it cannot open stay out.
    internal static BackupPackage OpenPackage(string path)
    {
        BackupPackage package;
        var catalog = BrimDeck.PluginHost.OfficialPackages.ReadCatalog(typeof(App).Assembly);
        var fileSets = catalog.Values.SelectMany(package => package.Plugin?.BackupFiles ?? []).ToArray();
        using (var stream = File.OpenRead(path)) package = ConfigBackup.Read(stream, ApplicationVersion.Parse(DesktopVersion), fileSets);
        if (package.ProtectedSecrets is not { Length: > 0 } file || package.Keys.Count > 0) return package;
        var keys = new Dictionary<Guid, string>();
        var allowed = catalog.Values
            .SelectMany(p => PackageCredentials.Entries(p.Plugin, package.Settings)).Select(e => e.Id).ToHashSet();
        try
        {
            foreach (var (id, encrypted) in JsonSerializer.Deserialize<Dictionary<Guid, string>>(file) ?? [])
            {
                if (!allowed.Contains(id)) continue;
                try
                {
                    var plain = ProtectedData.Unprotect(Convert.FromBase64String(encrypted), null, DataProtectionScope.CurrentUser);
                    try { keys[id] = Encoding.UTF8.GetString(plain); }
                    finally { CryptographicOperations.ZeroMemory(plain); }
                }
                catch (Exception ex) when (ex is CryptographicException or FormatException) { }
            }
        }
        catch (JsonException) { }
        return package.WithKeys(keys);
    }

    internal sealed record ImportOutcome(string BackupPath, IReadOnlyList<ImportNote> Notes);

    // Replaces the settings with the package's. map: the display here that takes the place of each display of the file that this
    // PC does not have (ConfigBackup.DisplaysToMatch). Throws IOException or UnauthorizedAccessException when the backup of what
    // is replaced cannot be written, before anything changes.
    internal ImportOutcome Import(BackupPackage package, IReadOnlyDictionary<string, BackupDisplay?> map)
    {
        var folder = ConfigBackup.BackupFolder(Store.DirectoryPath);
        Directory.CreateDirectory(folder);
        var backup = Path.Combine(folder, ConfigBackup.BackupName(DateTime.Now));
        WritePackage(backup, ExportContent(themes: true, sounds: true, prices: true, keys: false, beforeImport: true));
        ConfigBackup.PruneBackups(folder);

        var prepared = ConfigBackup.Prepare(package, Settings, map, here => ReadKey(here.InstanceId) is { Length: > 0 });
        var notes = new List<ImportNote>();
        if (package.Themes.Count > 0)
        {
            try { ConfigBackup.WriteThemes(PanelTheme.Folder, package.Themes); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { notes.Add(ConfigBackup.ThemesNotWritten); }
        }
        foreach (var spec in BackupFileSets)
        {
            string prefix = spec.ArchiveFolder + "/";
            var files = package.Files.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                .ToDictionary(pair => pair.Key[prefix.Length..], pair => pair.Value);
            try { BackupFiles.Write(spec, BackupFileRoot(spec), files); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { notes.Add(new(Loc.T("部分插件文件无法写入", "Some plugin files could not be written"), [spec.DataFolder, error.Message])); }
        }
        RestorePluginCollections(package.Collections, notes);
        // Starting with Windows is the registry's to say (StartupRegistration); the file's choice is made there too.
        if (!_isolated)
        {
            try { if (prepared.LaunchAtStartup != StartupRegistration.IsEnabled()) StartupRegistration.SetEnabled(prepared.LaunchAtStartup); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            try { prepared.LaunchAtStartup = StartupRegistration.IsEnabled(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        UpdateSettingsCore(prepared, () =>
        {
            var allowed = OfficialCatalog.Values.SelectMany(p => PackageCredentials.Entries(p.Plugin, prepared)).Select(e => e.Id).ToHashSet();
            foreach (var (id, key) in package.Keys.Where(pair => allowed.Contains(pair.Key)))
            {
                try { Secrets.Write(id, key); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException)
                { LogDesktopFailure(ex); }
            }
        });
        if (package.Themes.Count > 0) ApplyPanelTheme(reload: true);
        FlushSettings();
        notes.AddRange(ImportNotes(package, prepared, map));
        return new(backup, notes);
    }

    private List<ImportNote> ImportNotes(BackupPackage package, DeckSettings prepared, IReadOnlyDictionary<string, BackupDisplay?> map)
    {
        var here = Native.Displays.Current().Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unmatched = ConfigBackup.DisplaysToMatch(package.Settings, here).Where(d => !map.TryGetValue(d.Id, out var to) || to is null)
            .Select(d => d.Name.Length > 0 ? d.Name : Loc.T("显示器", "Display")).ToList();
        var notes = new List<ImportNote>();
        if (unmatched.Count > 0) notes.Add(new(Loc.T("这些显示器没有对应，它们的设置会保留，在“显示器与配置”中可以删除：",
                "These displays were given no counterpart. Their settings are kept and can be removed in Displays and profiles:"), unmatched));
        if (Plugins is { } runtime)
            foreach (var participant in runtime.GetProviders<BrimDeck.DesktopContracts.IPluginImportNotes>())
                notes.AddRange(participant.AfterImport(package, prepared));
        return notes;
    }
}
