using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using BrimDeck.Core;
using BrimDeck.Native;
using BrimDeck.PluginHost;
using BrimDeck.PluginSdk;
using JsonValue = System.Text.Json.Nodes.JsonValue;

namespace BrimDeck;

public partial class App
{
    internal ExternalPackagePreview PreviewExternalPackage(string archive) => _externalPackages.Preview(archive);
    internal BrimDeck.PluginSdk.PluginManifest? ExternalManifest(string id) => _externalPackages.Packages.FirstOrDefault(p => p.Manifest.Id == id)?.Manifest;
    internal Task ImportExternalPackageAsync(string archive, string digest)
    {
        string id = PreviewExternalPackage(archive).Manifest.Id;
        return ManagePackageAsync(id, PackageAction.Install, async () =>
        {
            if (ExternalManifest(id) is not null)
            {
                await _externalUpdater.UpdateAsync(archive, digest);
                _externalErrors.Remove(id);
                return;
            }
            var record = await Task.Run(() => _externalPackages.Import(archive, digest));
            _externalErrors.Remove(id);
            if (Plugins!.Plugins.All(p => p.Id != id))
                await Plugins.AddPackageAsync(ExternalPluginSession.Definition(record.Manifest, _externalPackages.PackageDirectory(id), new DesktopExternalServices(this)), Settings.IsPluginEnabled(id));
        }, packageFiles: true);
    }

    internal void ShowExternalPage(string id, string? focus, bool toggle = false)
    {
        var owner = Plugins?.Contributions.FirstOrDefault(c => c.Contribution.Id == id && c.Contribution.Kind == BrimDeck.PluginContracts.ContributionKind.Page);
        if (owner is null) return;
        SetUserHidden(false);
        var panel = _registeredPanels.Values.FirstOrDefault();
        panel?.OpenExternalPage(id, focus, toggle);
    }

    private string ExternalCredentialDirectory(string id)
    {
        BrimDeck.PluginSdk.PluginManifest.ValidateId(id);
        string path = Path.Combine(Store.DirectoryPath, "external-data", id);
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            try { if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("External data contains a reparse point."); }
            catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { }
        }
        return path;
    }
    private void ClearExternalCredentials(string id)
    {
        string directory = ExternalCredentialDirectory(id);
        foreach (var name in new[] { "secrets.dat", "secrets.dat.tmp" })
        {
            var path = Path.Combine(directory, name);
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Credential file is linked.");
            try { File.Delete(path); }
            catch (DirectoryNotFoundException) { }
        }
    }
    private sealed class DesktopExternalServices(App app) : IExternalCredentialTransactions
    {
        private static Guid CredentialId(string key)
        {
            if (!Regex.IsMatch(key, "^[a-zA-Z0-9_.-]{1,128}$")) throw new PluginException("invalid-message", "Invalid credential key.");
            return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("BrimDeck.external." + key)).AsSpan(0, 16));
        }
        public JsonNode? CaptureCredentials(string packageId)
        {
            var path = Path.Combine(app.ExternalCredentialDirectory(packageId), "secrets.dat");
            if (!File.Exists(path)) return null;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Credential file is linked.");
            return JsonNode.Parse(File.ReadAllBytes(path));
        }
        public JsonNode? PrepareCredentials(string packageId, JsonNode? previous, IReadOnlyDictionary<string, string?> writes)
        {
            if (writes.Count == 0) return previous?.DeepClone();
            var snapshot = previous?.DeepClone() as JsonObject ?? new();
            foreach (var (key, value) in writes)
            {
                string id = CredentialId(key).ToString();
                if (string.IsNullOrEmpty(value)) { snapshot.Remove(id); continue; }
                var bytes = Encoding.UTF8.GetBytes(value);
                try { snapshot[id] = Convert.ToBase64String(ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser)); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
            }
            return snapshot;
        }
        public void RestoreCredentials(string packageId, JsonNode? snapshot)
        {
            string directory = app.ExternalCredentialDirectory(packageId), path = Path.Combine(directory, "secrets.dat");
            foreach (var file in new[] { path, path + ".tmp" })
                if (File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Credential file is linked.");
            if (snapshot is null) { app.ClearExternalCredentials(packageId); return; }
            Directory.CreateDirectory(directory);
            using (var output = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            { System.Text.Json.JsonSerializer.Serialize(output, snapshot); output.Flush(true); }
            File.Move(path + ".tmp", path, true);
        }
        public async Task<JsonNode?> RequestAsync(string packageId, string type, JsonNode? payload, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            return await app.Dispatcher.InvokeAsync<JsonNode?>(() =>
            {
                cancellation.ThrowIfCancellationRequested();
                if (app.ExternalManifest(packageId) is not { } manifest) throw new PluginException("invalid-id", "Package is no longer installed.");
                if (type is "credential-read" or "credential-write")
                {
                    string key = payload?["key"]?.GetValue<string>() ?? "";
                    var credentialId = CredentialId(key);
                    var secrets = new ProviderSecrets(app.ExternalCredentialDirectory(packageId));
                    if (type == "credential-read") return JsonValue.Create(secrets.Read(credentialId));
                    secrets.Write(credentialId, payload?["value"]?.GetValue<string>() ?? ""); return null;
                }
                if (type == "clipboard-write") { Clipboard.SetText(payload?.GetValue<string>() ?? ""); return null; }
                if (type == "show-page")
                {
                    string id = payload?["id"]?.GetValue<string>() ?? "";
                    if (!manifest.Contributions.Any(c => c.Id == id && c.Kind == "page")) throw new PluginException("invalid-message", "Page is not owned by this package.");
                    app.ShowExternalPage(id, payload?["focus"]?.GetValue<string>(), payload?["toggle"]?.GetValue<bool>() == true); return null;
                }
                if (type == "show-settings")
                {
                    string id = payload?["id"]?.GetValue<string>() ?? "";
                    if (!app.Settings.IsPluginEnabled(packageId) || !manifest.Contributions.Any(c => c.Id == id && c.Kind == "settings") ||
                        app.Plugins?.Contributions.Any(c => c.PluginId == packageId && c.Contribution.Id == id &&
                            c.Contribution.Kind == BrimDeck.PluginContracts.ContributionKind.Settings) != true)
                        throw new PluginException("invalid-message", "Settings contribution is not active or owned by this package.");
                    app.ShowPluginSettings(id); return null;
                }
                if (type == "log")
                {
                    string category = payload?["category"]?.GetValue<string>() ?? "", diagnostic = payload?["diagnosticId"]?.GetValue<string>() ?? "";
                    if (!Regex.IsMatch(category, "^[a-zA-Z0-9_.-]{1,64}$") || !Regex.IsMatch(diagnostic, "^[a-zA-Z0-9_.-]{1,128}$")) throw new PluginException("invalid-message", "Logs accept category and diagnostic IDs only.");
                    System.Diagnostics.Trace.TraceInformation("Plugin {0}: {1}/{2}", packageId, category, diagnostic); return null;
                }
                throw new PluginException("unsupported-message", "Unknown plugin host service.");
            });
        }
    }
}
