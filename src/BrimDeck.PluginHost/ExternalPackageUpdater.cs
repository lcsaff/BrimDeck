using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using BrimDeck.PluginContracts;
using BrimDeck.PluginSdk;

namespace BrimDeck.PluginHost;

public sealed class ExternalUpdateInterruption(string phase) : IOException(phase);

// Credential snapshots contain host-encrypted data, never plaintext keys. Candidate
// writes stay in memory until the host seals them into an encrypted snapshot.
public interface IExternalCredentialTransactions : IExternalPluginServices
{
    JsonNode? CaptureCredentials(string packageId);
    JsonNode? PrepareCredentials(string packageId, JsonNode? previous, IReadOnlyDictionary<string, string?> writes);
    void RestoreCredentials(string packageId, JsonNode? snapshot);
}

public sealed class ExternalPackageUpdater(ExternalPackageStore store, PluginRuntime runtime, IPluginSettingsStore settings,
    IExternalPluginServices? services = null, Func<Task>? persistSettings = null)
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _operations = new();
    public PluginDefinition Definition(ExternalPackageRecord record)
    {
        var directory = store.PackageDirectory(record.Manifest.Id, out var manifest);
        return ExternalPluginSession.Definition(manifest, directory, services);
    }

    public void Recover() => Recover(store, settings, services, persistSettings is null ? null : () => persistSettings().GetAwaiter().GetResult());

    public static void Recover(ExternalPackageStore store, IPluginSettingsStore settings, IExternalPluginServices? services = null, Action? persistSettings = null)
    {
        foreach (var record in store.Transactions.Where(p => p.Pending is "update-staged" or "candidate-validated" or "update-committed"))
        {
            bool committed = record.Pending == "update-committed";
            settings.Write(record.Manifest.Id, null, committed ? record.CandidateSettings : record.PreviousSettings);
            (services as IExternalCredentialTransactions)?.RestoreCredentials(record.Manifest.Id, committed ? record.CandidateCredentials : record.PreviousCredentials);
            // Do not retire the recovery point until configuration is durably written.
            persistSettings?.Invoke();
            if (committed) store.CompleteUpdate(record.Manifest.Id, !record.Enabled);
            else store.RollbackUpdate(record.Manifest.Id);
        }
    }

    public async Task UpdateAsync(string archive, string digest, CancellationToken cancellation = default)
    {
        var preview = store.Preview(archive); string id = preview.Manifest.Id;
        var gate = _operations.GetOrAdd(id, _ => new(1)); await gate.WaitAsync(cancellation);
        ExternalPluginSession? candidate = null; ProbeContext? context = null; bool transferred = false, began = false;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            var previous = store.Packages.Single(p => p.Manifest.Id == id);
            if (previous.Manifest.Version == preview.Manifest.Version)
            {
                // Import revalidates the bytes and rejects a same-version replacement.
                store.Import(archive, digest); return;
            }
            var oldSettings = settings.Read(id, null);
            var credentials = services as IExternalCredentialTransactions;
            var staged = store.BeginUpdate(archive, digest, oldSettings, credentials?.CaptureCredentials(id)); began = true;
            await runtime.RemovePackageAsync(id);
            store.Checkpoint("old-stopped");
            cancellation.ThrowIfCancellationRequested();
            var candidateServices = new CandidateServices(services, id);
            context = new ProbeContext(id, oldSettings);
            if (previous.Enabled)
            {
                candidate = new(staged.Manifest, store.CandidateDirectory(staged), candidateServices);
                candidate.Activate(context);
                await candidate.WarmupAsync(cancellation);
            }
            var sealedCredentials = credentials?.PrepareCredentials(id, staged.PreviousCredentials, candidateServices.Credentials);
            store.MarkValidated(id, context.Settings, sealedCredentials);
            settings.Write(id, null, context.Settings); credentials?.RestoreCredentials(id, sealedCredentials);
            if (persistSettings is not null) await persistSettings();
            var committed = store.CommitUpdate(id);
            // Publication changes only the journal. The validated process already runs
            // from its final immutable version directory.
            candidateServices.Live = true;
            context.Detach();
            await runtime.AddPackageAsync(ExternalPluginSession.Definition(committed.Manifest, store.PackageDirectory(id), services, prepared: candidate), previous.Enabled);
            transferred = true;
            store.CompleteUpdate(id, !previous.Enabled);
        }
        catch (Exception error) when (error is not ExternalUpdateInterruption)
        {
            if (candidate is not null && !transferred) { await candidate.DisposeAsync(); candidate = null; }
            if (began && !transferred)
            {
                var pending = store.Transactions.Single(p => p.Manifest.Id == id);
                await runtime.RemovePackageAsync(id);
                settings.Write(id, null, pending.PreviousSettings);
                (services as IExternalCredentialTransactions)?.RestoreCredentials(id, pending.PreviousCredentials);
                if (persistSettings is not null) await persistSettings();
                var old = store.RollbackUpdate(id);
                await runtime.AddPackageAsync(Definition(old), old.Enabled);
            }
            throw;
        }
        finally
        {
            if (!transferred && candidate is not null) await candidate.DisposeAsync();
            context?.Detach(); gate.Release();
        }
    }

    public async Task EnableAsync(string id, bool enabled, CancellationToken cancellation = default)
    {
        var gate = _operations.GetOrAdd(id, _ => new(1)); await gate.WaitAsync(cancellation);
        try
        {
            var record = store.Packages.Single(p => p.Manifest.Id == id);
            if (!enabled || record.Previous is null)
            { await runtime.SetEnabledAsync(id, enabled); store.SetEnabled(id, enabled); return; }
            await runtime.RemovePackageAsync(id);
            ExternalPluginSession? candidate = null;
            var context = new ProbeContext(id, settings.Read(id, null));
            bool published = false;
            try
            {
                var candidateServices = new CandidateServices(services, id);
                string directory = store.PackageDirectory(id, out var manifest);
                candidate = new(manifest, directory, candidateServices); candidate.Activate(context);
                await candidate.WarmupAsync(cancellation);
                settings.Write(id, null, context.Settings);
                var credentials = services as IExternalCredentialTransactions;
                credentials?.RestoreCredentials(id, credentials.PrepareCredentials(id, credentials.CaptureCredentials(id), candidateServices.Credentials));
                if (persistSettings is not null) await persistSettings();
                candidateServices.Live = true; context.Detach();
                store.MarkActivationCommitted(id, context.Settings, credentials?.CaptureCredentials(id));
                await runtime.AddPackageAsync(ExternalPluginSession.Definition(manifest, store.PackageDirectory(id), services, prepared: candidate), true);
                candidate = null; published = true; store.CompleteUpdate(id, false);
            }
            catch
            {
                if (published) throw;
                if (candidate is not null) await candidate.DisposeAsync();
                settings.Write(id, null, record.PreviousSettings);
                (services as IExternalCredentialTransactions)?.RestoreCredentials(id, record.PreviousCredentials);
                if (persistSettings is not null) await persistSettings();
                var old = store.RollbackUpdate(id); store.SetEnabled(id, true);
                await runtime.AddPackageAsync(Definition(old), true); throw;
            }
            finally { context.Detach(); }
        }
        finally { gate.Release(); }
    }

    private sealed class ProbeContext(string id, JsonNode? original) : IPluginContext
    {
        private readonly CancellationTokenSource _lifetime = new();
        private readonly List<IDisposable> _resources = [];
        private bool _detached;
        public JsonNode? Settings { get; private set; } = original?.DeepClone();
        public string PluginId => id;
        public CancellationToken Lifetime => _lifetime.Token;
        public void Register(PluginContracts.PluginContribution contribution) { }
        public void Own(IDisposable resource) => _resources.Add(resource);
        public void Publish(string contributionId, JsonNode? state) { }
        public byte[] ReadResource(string relativePath) => throw new NotSupportedException();
        public JsonNode? ReadSettings(string? profileId) => Settings?.DeepClone();
        public void WriteSettings(string? profileId, JsonNode? value) => Settings = value?.DeepClone();
        public void Detach()
        {
            if (_detached) return; _detached = true;
            foreach (var resource in _resources) resource.Dispose(); _lifetime.Dispose();
        }
    }

    private sealed class CandidateServices(IExternalPluginServices? live, string owner) : IExternalPluginServices
    {
        public Dictionary<string, string?> Credentials { get; } = [];
        public bool Live { get; set; }
        public Task<JsonNode?> RequestAsync(string packageId, string type, JsonNode? payload, CancellationToken cancellation)
        {
            if (packageId != owner) throw new PluginException("invalid-id", "Candidate ownership mismatch.");
            if (!Live)
            {
                if (type == "credential-write") { Credentials[payload!["key"]!.GetValue<string>()] = payload["value"]?.GetValue<string>(); return Task.FromResult<JsonNode?>(null); }
                if (type == "credential-read" && Credentials.TryGetValue(payload!["key"]!.GetValue<string>(), out var value)) return Task.FromResult<JsonNode?>(JsonValue.Create(value));
                if (type is "show-page" or "clipboard-write" or "log") return Task.FromResult<JsonNode?>(null);
            }
            return live?.RequestAsync(packageId, type, payload, cancellation) ?? Task.FromResult<JsonNode?>(null);
        }
    }
}
