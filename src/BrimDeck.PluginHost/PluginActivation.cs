using System.Text.Json.Nodes;
using BrimDeck.PluginContracts;

namespace BrimDeck.PluginHost;

// Each activation owns a new context. Background completions holding the old one can never
// publish into a later activation, even when both have the same plugin and contribution IDs.
internal sealed class PluginActivation : IPluginContext
{
    private readonly object _gate = new();
    private readonly HashSet<string> _declared;
    private readonly Dictionary<string, PluginContribution> _contributions = [];
    private sealed class Cleanup(Func<ValueTask> release)
    {
        private Task? _release;
        public async Task Finish(TimeSpan timeout)
        {
            try
            {
                _release ??= release().AsTask();
                await _release.WaitAsync(timeout);
            }
            catch when (_release?.IsCompleted != false)
            {
                _release = null;
                throw;
            }
        }
    }
    private readonly List<Cleanup> _resources = [];
    private readonly HashSet<Task> _tasks = [];
    private readonly CancellationTokenSource _lifetime = new();
    private readonly IPluginSettingsStore _settings;
    private readonly SynchronizationContext? _dispatcher;
    private readonly int _dispatcherThread = Environment.CurrentManagedThreadId;
    private readonly Action _changed;
    private bool _committed, _retired;
    private Task? _cancelling;
    internal Func<string, FileStream?>? ExternalFileReader { private get; set; }
    internal Func<string, byte[]>? ResourceReader { private get; set; }

    public PluginActivation(PluginManifest manifest, IPluginSettingsStore settings, SynchronizationContext? dispatcher, Action changed)
    {
        PluginId = manifest.Id;
        _declared = new(manifest.ContributionIds, StringComparer.Ordinal);
        _settings = settings;
        _dispatcher = dispatcher;
        _changed = changed;
        Lifetime = _lifetime.Token;
    }

    public string PluginId { get; }
    internal Guid Id { get; } = Guid.NewGuid();
    public CancellationToken Lifetime { get; }

    public void Register(PluginContribution contribution)
    {
        ArgumentNullException.ThrowIfNull(contribution);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_retired, this);
            if (_committed) throw new InvalidOperationException("Register contributions during activation.");
            if (!_declared.Contains(contribution.Id)) throw new InvalidDataException($"Undeclared contribution '{contribution.Id}'.");
            if (!Enum.IsDefined(contribution.Kind) || string.IsNullOrWhiteSpace(contribution.Title))
                throw new InvalidDataException($"Invalid descriptor for '{contribution.Id}'.");
            if (!_contributions.TryAdd(contribution.Id, Copy(contribution)))
                throw new InvalidDataException($"Duplicate contribution '{contribution.Id}'.");
        }
    }

    public void Own(IDisposable resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        lock (_gate)
        {
            if (!_retired) { _resources.Add(new(() => { resource.Dispose(); return ValueTask.CompletedTask; })); return; }
        }
        resource.Dispose();
    }

    internal void OwnAsync(IAsyncDisposable resource)
    {
        lock (_gate) _resources.Add(new(resource.DisposeAsync));
    }

    public void Track(Task work)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_retired, this);
            _tasks.RemoveWhere(task => task.IsCompleted);
            if (!work.IsCompleted) _tasks.Add(work);
        }
    }

    internal void Commit()
    {
        lock (_gate) _committed = true;
    }

    public void Publish(string contributionId, JsonNode? state)
    {
        lock (_gate)
        {
            if (_retired) return;
            if (!_contributions.TryGetValue(contributionId, out var item))
                throw new InvalidOperationException($"Unknown contribution '{contributionId}'.");
            _contributions[contributionId] = item with { State = state?.DeepClone() };
            if (!_committed) return;
        }
        _changed();
    }

    private static PluginContribution Copy(PluginContribution value) => value with { State = value.State?.DeepClone() };
    internal PluginContribution[] List()
    {
        lock (_gate) return _contributions.Values.Select(Copy).ToArray();
    }

    internal bool Has(string id, out ContributionKind kind)
    {
        lock (_gate)
        {
            if (!_retired && _contributions.TryGetValue(id, out var item)) { kind = item.Kind; return true; }
            kind = default; return false;
        }
    }

    public FileStream? OpenExternalFile(string relativePath)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_retired, this);
            return ExternalFileReader?.Invoke(relativePath);
        }
    }

    public byte[] ReadResource(string relativePath)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_retired, this);
            return ResourceReader?.Invoke(relativePath) ?? throw new FileNotFoundException("This activation has no packaged resources.", relativePath);
        }
    }

    public JsonNode? ReadSettings(string? profileId)
    {
        JsonNode? value = null;
        OnSettingsThread(() =>
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_retired, this);
                value = _settings.Read(PluginId, profileId)?.DeepClone();
            }
        });
        return value;
    }

    public void WriteSettings(string? profileId, JsonNode? value)
    {
        OnSettingsThread(() =>
        {
            lock (_gate)
                if (!_retired) _settings.Write(PluginId, profileId, value?.DeepClone());
        });
    }

    // Queue before acquiring the context lock. When a background write races a disable on
    // the dispatcher, the dispatcher can retire the context and the queued write then expires.
    private void OnSettingsThread(Action work)
    {
        if (_dispatcher != null && Environment.CurrentManagedThreadId != _dispatcherThread)
            _dispatcher.Send(_ => work(), null);
        else work();
    }

    internal void Withdraw()
    {
        lock (_gate)
        {
            _retired = true;
            ResourceReader = null;
            ExternalFileReader = null;
            _contributions.Clear();
        }
    }

    internal void BeginCancellation() => _cancelling ??= _lifetime.CancelAsync();

    internal async Task<string?> RetireAsync(TimeSpan timeout)
    {
        try
        {
            BeginCancellation();
            try { await _cancelling!.WaitAsync(timeout); }
            catch when (_cancelling!.IsCompleted) { /* Cancellation callbacks have exited. */ }
            var pending = Task.WhenAll(_tasks);
            try { await pending.WaitAsync(timeout); }
            catch (Exception) when (pending.IsCompleted) { /* Work has exited, even if cancelled or faulted. */ }
            _tasks.Clear();
        }
        catch (Exception error) { return $"Stopping background work: {error.Message}"; }
        for (int i = _resources.Count - 1; i >= 0; i--)
        {
            try { await _resources[i].Finish(timeout); }
            catch (Exception error) { return $"Releasing resources: {error.Message}"; }
            _resources.RemoveAt(i);
        }
        _lifetime.Dispose();
        return null;
    }
}
