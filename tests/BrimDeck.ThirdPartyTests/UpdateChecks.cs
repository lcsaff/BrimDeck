using BrimDeck.PluginHost;
using BrimDeck.PluginSdk;

internal static partial class Program
{
    static partial void RegisterUpdate(Dictionary<string, Func<Task>> groups) => groups["update"] = Updates;
    private static string WorkerPackage(string root, string version, string mode = "normal", string? navigationIcon = null)
    {
        string payload = Path.Combine(root, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(payload);
        foreach (var file in Directory.GetFiles(WorkerDirectory)) File.Copy(file, Path.Combine(payload, Path.GetFileName(file)));
        File.WriteAllText(Path.Combine(payload, "fixture-mode.txt"), mode);
        File.WriteAllText(Path.Combine(payload, "fixture-version.txt"), version);
        string archive = payload + ".brimplugin";
        var manifest = WorkerManifest(version: version);
        manifest.Contributions[1] = manifest.Contributions[1] with { NavigationIcon = navigationIcon };
        PackageArchive.Pack(manifest, payload, archive); return archive;
    }
    private static async Task Updates()
    {
        using var temp = new TempDirectory();
        string v1 = WorkerPackage(temp.Path, "1.0.0"), v2 = WorkerPackage(temp.Path, "1.1.0"), broken = WorkerPackage(temp.Path, "1.2.0", "broken");
        foreach (var point in new[] { "normal", "update-staged", "old-stopped", "candidate-validated", "update-committed" })
        {
            string root = Path.Combine(temp.Path, point);
            var settings = new FileSettings(Path.Combine(root, "settings.json"));
            settings.Write("fixture.worker", null, new System.Text.Json.Nodes.JsonObject { ["endpoint"] = "http://test.local", ["language"] = "English" });
            var store = new ExternalPackageStore(root, checkpoint: phase => { if (phase == point) throw new ExternalUpdateInterruption(phase); });
            var installed = store.Import(v1, store.Preview(v1).Digest);
            await using (var runtime = new PluginRuntime(new Version(1, 0), settings))
            {
                var updater = new ExternalPackageUpdater(store, runtime, settings);
                await runtime.LoadAsync([updater.Definition(installed)]);
                Check((await runtime.ExecuteAsync("fixture.worker.run")).Value?["version"]?.GetValue<string>() == "1.0.0", "initial command executes v1: " + point);
                try { await updater.UpdateAsync(v2, store.Preview(v2).Digest); } catch (ExternalUpdateInterruption) { }
                if (point == "normal")
                {
                    Check((await runtime.ExecuteAsync("fixture.worker.run")).Value?["version"]?.GetValue<string>() == "1.1.0", "successful update executes v2 code");
                    await updater.EnableAsync("fixture.worker", false);
                    await updater.EnableAsync("fixture.worker", true);
                    Check((await runtime.ExecuteAsync("fixture.worker.run")).Value?["version"]?.GetValue<string>() == "1.1.0", "prepared update session is consumed only once");
                    Check(settings.Read("fixture.worker", null)?["language"]?.GetValue<string>() == "English", "successful update preserves settings");
                    try { await updater.UpdateAsync(broken, store.Preview(broken).Digest); throw new Exception("broken update accepted"); }
                    catch (PluginException) { }
                    Check((await runtime.ExecuteAsync("fixture.worker.run")).Value?["version"]?.GetValue<string>() == "1.1.0" && store.Packages.Single().Manifest.Version == "1.1.0", "failed candidate restores actual v2 command and index");
                    await updater.UpdateAsync(v2, store.Preview(v2).Digest);
                    Check(store.Packages.Count == 1, "duplicate update remains one record");
                    await updater.EnableAsync("fixture.worker", false);
                    await updater.EnableAsync("fixture.worker", true);
                    Check((await runtime.ExecuteAsync("fixture.worker.run")).Value?["version"]?.GetValue<string>() == "1.1.0", "updated package creates a fresh process after disable and reenable");
                }
            }
            store = new ExternalPackageStore(root);
            settings = new FileSettings(Path.Combine(root, "settings.json"));
            if (point == "candidate-validated")
            {
                try { ExternalPackageUpdater.Recover(store, settings, persistSettings: () => throw new IOException("disk full")); }
                catch (IOException) { }
                Check(File.ReadAllText(Path.Combine(root, "index.json")).Contains("candidate-validated"), "failed recovery persistence retains the journal for retry");
            }
            await using var restarted = new PluginRuntime(new Version(1, 0), settings);
            var recovery = new ExternalPackageUpdater(store, restarted, settings);
            recovery.Recover();
            await restarted.LoadAsync(store.Packages.Select(recovery.Definition));
            string expected = point is "normal" or "update-committed" ? "1.1.0" : "1.0.0";
            Check((await restarted.ExecuteAsync("fixture.worker.run")).Value?["version"]?.GetValue<string>() == expected && store.Packages.Count == 1,
                "real runtime recovery executes one effective version: " + point);
        }
        var disabledStore = new ExternalPackageStore(Path.Combine(temp.Path, "disabled"));
        var old = disabledStore.Import(v1, disabledStore.Preview(v1).Digest); disabledStore.SetEnabled(old.Manifest.Id, false);
        var disabledSettings = new MemorySettings();
        await using var disabledRuntime = new PluginRuntime(new Version(1, 0), disabledSettings);
        var disabledUpdater = new ExternalPackageUpdater(disabledStore, disabledRuntime, disabledSettings);
        await disabledRuntime.LoadAsync([disabledUpdater.Definition(old)], new HashSet<string> { old.Manifest.Id });
        await disabledUpdater.UpdateAsync(broken, disabledStore.Preview(broken).Digest);
        Check(disabledRuntime.Contributions.Count == 0 && !disabledStore.Packages.Single().Enabled, "disabled package update remains disabled");
        try { await disabledUpdater.EnableAsync(old.Manifest.Id, true); } catch (PluginException) { }
        Check((await disabledRuntime.ExecuteAsync("fixture.worker.run")).Value?["version"]?.GetValue<string>() == "1.0.0", "first activation failure after disabled update executes previous version");
        string legacyStoreRoot = Path.Combine(temp.Path, "legacy-disabled");
        var legacyStore = new ExternalPackageStore(legacyStoreRoot);
        var legacy = legacyStore.Import(v1, legacyStore.Preview(v1).Digest);
        legacyStore.SetEnabled(legacy.Manifest.Id, false);
        string withIcon = WorkerPackage(temp.Path, "1.1.0", navigationIcon: "languages");
        await using var legacyRuntime = new PluginRuntime(new Version(1, 0), disabledSettings);
        var legacyUpdater = new ExternalPackageUpdater(legacyStore, legacyRuntime, disabledSettings);
        await legacyUpdater.UpdateAsync(withIcon, legacyStore.Preview(withIcon).Digest);
        string legacyIndex = Path.Combine(legacyStoreRoot, "index.json");
        RemoveNavigationIconFromIndex(legacyIndex, legacy.Manifest.Id, 1);
        legacyStore = new ExternalPackageStore(legacyStoreRoot);
        legacyUpdater = new ExternalPackageUpdater(legacyStore, legacyRuntime, disabledSettings);
        await legacyUpdater.EnableAsync(legacy.Manifest.Id, true);
        Check(legacyRuntime.GetPackageProvider<ExternalPluginSession>(legacy.Manifest.Id)?.Manifest.Contributions[1].NavigationIcon == "languages",
            "enabling a disabled update indexed by the older host uses its installed navigation icon");
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        try { await disabledUpdater.UpdateAsync(v2, disabledStore.Preview(v2).Digest, cancelled.Token); } catch (OperationCanceledException) { }
        Check(disabledStore.Packages.Single().Manifest.Version == "1.0.0", "cancelled update leaves effective version intact");
        var slowCandidate = WorkerPackage(temp.Path, "1.3.0", "delay");
        using (var inProgressCancel = new CancellationTokenSource(150))
        {
            try { await disabledUpdater.UpdateAsync(slowCandidate, disabledStore.Preview(slowCandidate).Digest, inProgressCancel.Token); } catch (OperationCanceledException) { }
            Check((await disabledRuntime.ExecuteAsync("fixture.worker.run")).Value?["version"]?.GetValue<string>() == "1.0.0", "cancellation during candidate startup restores a working old process");
        }
        var gcStore = new ExternalPackageStore(Path.Combine(temp.Path, "cleanup"));
        var gcOld = gcStore.Import(v1, gcStore.Preview(v1).Digest);
        string lockedOld = Path.Combine(gcStore.PackageDirectory(gcOld.Manifest.Id), "fixture-mode.txt");
        await using (var gcRuntime = new PluginRuntime(new Version(1, 0), new MemorySettings()))
        {
            var gcUpdater = new ExternalPackageUpdater(gcStore, gcRuntime, new MemorySettings());
            await gcRuntime.LoadAsync([gcUpdater.Definition(gcOld)]);
            File.SetAttributes(lockedOld, FileAttributes.ReadOnly);
            try { await gcUpdater.UpdateAsync(v2, gcStore.Preview(v2).Digest); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            finally { if (File.Exists(lockedOld)) File.SetAttributes(lockedOld, FileAttributes.Normal); }
            Check((await gcRuntime.ExecuteAsync("fixture.worker.run")).Value?["version"]?.GetValue<string>() == "1.1.0" && gcStore.Packages.Single().Manifest.Version == "1.1.0",
                "partial old-version cleanup failure keeps the committed new runtime and settings");
            gcUpdater.Recover();
        }
        var migrationStore = new ExternalPackageStore(Path.Combine(temp.Path, "migration"));
        var migrationSettings = new FileSettings(Path.Combine(temp.Path, "migration-settings.json"));
        migrationSettings.Write("fixture.worker", null, new System.Text.Json.Nodes.JsonObject { ["endpoint"] = "http://fixture", ["schema"] = "1.0.0" });
        var credentials = new MemoryCredentials(); credentials.RestoreCredentials("fixture.worker", new System.Text.Json.Nodes.JsonObject { ["api-key"] = "b2xkLWtleQ==" });
        var initial = migrationStore.Import(v1, migrationStore.Preview(v1).Digest);
        await using var migrationRuntime = new PluginRuntime(new Version(1, 0), migrationSettings);
        var migrationUpdater = new ExternalPackageUpdater(migrationStore, migrationRuntime, migrationSettings, credentials);
        await migrationRuntime.LoadAsync([migrationUpdater.Definition(initial)]);
        var failure = WorkerPackage(temp.Path, "1.1.0", "migrate-fail");
        try { await migrationUpdater.UpdateAsync(failure, migrationStore.Preview(failure).Digest); } catch (PluginException) { }
        Check(migrationSettings.Read("fixture.worker", null)?["schema"]?.GetValue<string>() == "1.0.0" && credentials.Key == "old-key", "failed migration restores persisted settings and credentials");
        var success = WorkerPackage(temp.Path, "1.2.0", "migrate-success");
        await migrationUpdater.UpdateAsync(success, migrationStore.Preview(success).Digest);
        Check(new FileSettings(Path.Combine(temp.Path, "migration-settings.json")).Read("fixture.worker", null)?["schema"]?.GetValue<string>() == "1.2.0" && credentials.Key == "candidate-key", "successful migration commits actual settings and credentials");
        Check(!File.ReadAllText(Path.Combine(temp.Path, "migration/index.json")).Contains("candidate-key"), "update journal never persists plaintext credentials");
    }

    private sealed class FileSettings(string path) : IPluginSettingsStore
    {
        public System.Text.Json.Nodes.JsonNode? Read(string id, string? profile) => File.Exists(path) ? System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))?[id]?.DeepClone() : null;
        public void Write(string id, string? profile, System.Text.Json.Nodes.JsonNode? value)
        {
            var all = File.Exists(path) ? System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject() : new System.Text.Json.Nodes.JsonObject();
            all[id] = value?.DeepClone(); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", all.ToJsonString()); File.Move(path + ".tmp", path, true);
        }
    }
    private sealed class MemoryCredentials : IExternalCredentialTransactions
    {
        private System.Text.Json.Nodes.JsonObject _encrypted = new();
        public string Key => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(_encrypted["api-key"]!.GetValue<string>()));
        public System.Text.Json.Nodes.JsonNode? CaptureCredentials(string id) => _encrypted.DeepClone();
        public System.Text.Json.Nodes.JsonNode? PrepareCredentials(string id, System.Text.Json.Nodes.JsonNode? previous, IReadOnlyDictionary<string, string?> writes)
        {
            var next = previous?.DeepClone().AsObject() ?? new();
            foreach (var (key, value) in writes) next[key] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value ?? "")); return next;
        }
        public void RestoreCredentials(string id, System.Text.Json.Nodes.JsonNode? snapshot) => _encrypted = snapshot?.DeepClone().AsObject() ?? new();
        public Task<System.Text.Json.Nodes.JsonNode?> RequestAsync(string id, string type, System.Text.Json.Nodes.JsonNode? payload, CancellationToken cancellation) => Task.FromResult<System.Text.Json.Nodes.JsonNode?>(null);
    }
}
