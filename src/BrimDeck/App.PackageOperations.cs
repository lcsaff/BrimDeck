using System.IO;
using BrimDeck.Core;
using BrimDeck.PluginHost;

namespace BrimDeck;

public partial class App
{
    private readonly SemaphoreSlim _pluginOperations = new(1);
    private PluginPackageStore _packageStore = null!;
    private ExternalPackageStore _externalPackages = null!;
    private ExternalPackageUpdater _externalUpdater = null!;
    private readonly Dictionary<string, string> _externalErrors = new(StringComparer.Ordinal);
    internal IReadOnlyDictionary<string, OfficialPackage> OfficialCatalog { get; private set; } = new Dictionary<string, OfficialPackage>();
    internal IReadOnlyList<PackageStatus> PackageStatuses { get; private set; } = [];
    internal enum PackageAction { Install, Remove, Enable, Disable }
    internal (string Id, PackageAction Action)? RunningPackage { get; private set; }
    internal bool PackageOperationRunning => RunningPackage.HasValue;
    private readonly Dictionary<string, string> _operationErrors = new(StringComparer.Ordinal);
    internal string? PackageOperationError(string id) => _operationErrors.GetValueOrDefault(id);

    private PackageDiscovery InitializePackageStore()
    {
        OfficialCatalog = OfficialPackages.ReadCatalog(typeof(App).Assembly);
        var directory = PortableUpdate.IsPortable(_installDirectory) ? _installDirectory : Store.DirectoryPath;
        _packageStore = new(Path.Combine(directory, "plugin-store"), Path.Combine(_installDirectory, "plugins"), OfficialCatalog);
        var discovery = _packageStore.Initialize(ClearPackageData);
        _externalPackages = new(Path.Combine(directory, "plugin-store", "external"), OfficialCatalog.Keys,
            OfficialCatalog.Values.SelectMany(p => p.Plugin?.ContributionIds ?? []));
        ExternalPackageUpdater.Recover(_externalPackages, new DesktopPluginSettings(this), new DesktopExternalServices(this), () => Store.Save(Settings));
        foreach (var record in _externalPackages.Packages.Where(p => p.Pending == "remove").ToArray())
            _externalPackages.FinishRemoval(record.Manifest.Id, ClearPackageData);
        var external = new List<PluginDefinition>();
        foreach (var record in _externalPackages.Packages)
        {
            try
            {
                var packageDirectory = _externalPackages.PackageDirectory(record.Manifest.Id, out var manifest);
                external.Add(ExternalPluginSession.Definition(manifest, packageDirectory, new DesktopExternalServices(this)));
            }
            catch (Exception error) when (error is not OutOfMemoryException) { _externalErrors[record.Manifest.Id] = error.Message; }
        }
        UpdatePackageStatuses();
        return new(discovery.Plugins.Concat(external).ToArray(), discovery.Errors);
    }

    private void UpdatePackageStatuses()
    {
        PackageStatuses = _packageStore.Status.Concat(_externalPackages.Packages.Select(p =>
            new PackageStatus(p.Manifest.Id, _externalErrors.ContainsKey(p.Manifest.Id) ? PackageState.Invalid : PackageState.Installed,
                _externalErrors.GetValueOrDefault(p.Manifest.Id), p.Pending == "remove"))).ToArray();
        PackageErrors = PackageStatuses.Where(p => p.State is PackageState.NotInstalled or PackageState.Missing or PackageState.Invalid || p.Error != null)
            .ToDictionary(p => p.Id, p => p.Error ?? Loc.T("包文件不可用", "Package files unavailable"), StringComparer.Ordinal);
    }

    private Task PersistSettingsAsync()
    {
        _save.Stop();
        Profiles.Keep(Settings);
        string text = Store.Serialize(Settings);
        _writing = _writing.ContinueWith(_ => Store.Write(text), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        return _writing;
    }

    internal Task InstallPluginPackageAsync(string id, string? archive = null) => ManagePackageAsync(id, PackageAction.Install, async () =>
    {
        if (Plugins!.Plugins.Any(p => p.Id == id)) return;
        var definition = await Task.Run(() => _packageStore.Install(id, archive));
        await Plugins.AddPackageAsync(definition, Settings.IsPluginEnabled(id));
    }, packageFiles: true);

    internal Task RemovePluginPackageAsync(string id, bool clearData) => ManagePackageAsync(id, PackageAction.Remove, async () =>
    {
        if (!OfficialCatalog.ContainsKey(id))
        {
            await Task.Run(() => _externalPackages.BeginRemoval(id, clearData));
            await Plugins!.RemovePackageAsync(id);
            await _writing;
            await Task.Run(() => _externalPackages.FinishRemoval(id, ClearPackageData));
            _externalErrors.Remove(id);
            return;
        }
        await Task.Run(() => _packageStore.BeginRemoval(id, clearData));
        await Plugins!.RemovePackageAsync(id);
        await _writing;
        await Task.Run(() => _packageStore.FinishRemoval(id, ClearPackageData));
    }, packageFiles: true);

    internal bool PackageRemovalPending(string id) => PackageStatuses.Any(p => p.Id == id && p.Removing);

    private async Task ManagePackageAsync(string id, PackageAction action, Func<Task> operation, bool packageFiles = false)
    {
        await _pluginOperations.WaitAsync();
        try
        {
            if (Exiting) return;
            RunningPackage = (id, action);
            _operationErrors.Remove(id);
            _settingsWindow?.RefreshPluginManagement();
            await operation();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _operationErrors[id] = error.Message;
            if (packageFiles && OfficialCatalog.ContainsKey(id)) _packageStore.RecordError(id, error);
            else if (packageFiles) _externalErrors[id] = error.Message;
        }
        finally
        {
            UpdatePackageStatuses();
            RunningPackage = null;
            _pluginOperations.Release();
            if (!Exiting) _settingsWindow?.RefreshPluginManagement();
        }
    }

    internal IReadOnlyList<string> PackageDataScope(string id)
    {
        var items = new List<string> { Loc.T("插件配置（全局和所有方案）", "Plugin settings (global and every profile)") };
        if (!OfficialCatalog.ContainsKey(id) || CredentialIds(id).Any()) items.Add(Loc.T("此插件的已保存凭据", "Saved credentials for this plugin"));
        items.AddRange(OfficialCatalog.GetValueOrDefault(id)?.Plugin?.DataPaths ?? []);
        return items;
    }

    private IEnumerable<Guid> CredentialIds(string id) => PackageCredentials.Keys(OfficialCatalog.GetValueOrDefault(id)?.Plugin, Settings);

    private void ClearPackageData(string id)
    {
        if (!OfficialCatalog.ContainsKey(id)) ClearExternalCredentials(id);
        foreach (var entry in OfficialCatalog.GetValueOrDefault(id)?.Plugin?.DataPaths ?? [])
        {
            if (entry != Path.GetFileName(entry) || entry.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || entry is "." or "..")
                throw new InvalidDataException($"Invalid plugin data path: {entry}");
            var path = Path.Combine(Store.DirectoryPath, entry);
            FileAttributes attributes;
            try { attributes = File.GetAttributes(path); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            if (attributes.HasFlag(FileAttributes.Directory))
                Directory.Delete(path, recursive: !attributes.HasFlag(FileAttributes.ReparsePoint));
            else File.Delete(path);
        }

        foreach (var spec in OfficialCatalog.GetValueOrDefault(id)?.Plugin?.BackupCollections ?? [])
            File.Delete(CollectionFile(spec) + ".restore");
        bool starting = Dispatcher.CheckAccess();
        var stored = Dispatcher.Invoke(() =>
        {
            var otherCredentials = OfficialCatalog.Keys.Where(other => other != id).SelectMany(CredentialIds).ToHashSet();
            foreach (var credential in CredentialIds(id).Distinct().Where(credential => !otherCredentials.Contains(credential)))
                Secrets.Delete(credential);
            var next = Settings.Copy();
            PluginSettings.Reset(next, id);
            Profiles.Keep(next);
            Settings = next;
            _profileSettings.Clear();
            if (!starting) return PersistSettingsAsync();
            // Startup recovery runs before ordinary settings writes can be queued.
            Store.Save(next);
            return Task.CompletedTask;
        });
        stored.GetAwaiter().GetResult();
    }
}
