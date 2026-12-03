using System.Text.Json.Nodes;
using BrimDeck.PluginContracts;

namespace BrimDeck.PluginHost;

public sealed class PluginRuntime(Version hostVersion, IPluginSettingsStore settings, SynchronizationContext? dispatcher = null,
    Action<IPluginContext, IOfficialPlugin>? attach = null) : IDisposable, IAsyncDisposable
{
    private sealed class Entry(PluginDefinition definition, bool enabled)
    {
        public PluginDefinition Definition { get; } = definition;
        public PluginManifest Manifest => Definition.Manifest;
        public bool Enabled = enabled, Eligible, Duplicate, Removing;
        public string? ManifestError, DependencyError, StartupError, CallbackError, CleanupError;
        public IOfficialPlugin? Instance;
        public PluginActivation? Context;
        public PluginActivation? Retiring;
        public readonly Dictionary<(string Contribution, string Window), PluginView> Views = [];

        public PluginInfo Describe()
        {
            var status = CleanupError != null ? PluginStatus.Failed : Retiring != null ? PluginStatus.Stopping
                : !Enabled ? PluginStatus.Disabled : ManifestError != null || StartupError != null ? PluginStatus.Failed
                : Context != null ? PluginStatus.Active : PluginStatus.Unavailable;
            return new(Manifest.Id, Enabled, status, CleanupError ?? ManifestError ?? StartupError ?? DependencyError ?? CallbackError)
                { Name = Manifest.Name, NameEn = Manifest.NameEn };
        }
    }

    private readonly object _management = new();
    private readonly SemaphoreSlim _operations = new(1);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly List<Entry> _ordered = [];
    private readonly SynchronizationContext? _dispatcher = dispatcher ?? SynchronizationContext.Current;
    private readonly int _dispatcherThread = Environment.CurrentManagedThreadId;
    private bool _loaded, _disposed;
    private int _notificationQueued;

    public IReadOnlyList<PluginInfo> Plugins
    {
        get { lock (_management) return _entries.Values.Select(e => e.Describe()).ToArray(); }
    }

    public IReadOnlyList<RegisteredContribution> Contributions
    {
        get
        {
            lock (_management)
                return _ordered.Where(e => e.Context != null)
                    .SelectMany(e => e.Context!.List().Select(item => new RegisteredContribution(e.Manifest.Id, item, e.Context.Id))).ToArray();
        }
    }

    public event Action? Changed;

    public void Load(IEnumerable<PluginDefinition> definitions, IReadOnlySet<string>? disabled = null) =>
        LoadAsync(definitions, disabled).GetAwaiter().GetResult();

    public Task LoadAsync(IEnumerable<PluginDefinition> definitions, IReadOnlySet<string>? disabled = null) => ManageAsync(async () =>
    {
        lock (_management)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_loaded) throw new InvalidOperationException("This official package catalog is already loaded.");
            foreach (var group in definitions.GroupBy(d => d.Manifest.Id, StringComparer.Ordinal))
            {
                var entry = new Entry(group.First(), disabled?.Contains(group.Key) != true) { Duplicate = group.Count() > 1 };
                _entries.Add(group.Key, entry);
            }
            _loaded = true;
            ValidateCatalog();
        }
        await ReconcileAsync();
    });

    public Task SetEnabledAsync(string id, bool enabled) => ManageAsync(async () =>
    {
        lock (_management)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_entries.TryGetValue(id, out var entry)) throw new KeyNotFoundException($"Unknown plugin ID '{id}'.");
            if (entry.Removing) throw new InvalidOperationException("Finish removing this package before changing its selection.");
            entry.Enabled = enabled;
            entry.StartupError = null;
            entry.CallbackError = null;
        }
        await ReconcileAsync();
    });

    public void SetEnabled(string id, bool enabled) => SetEnabledAsync(id, enabled).GetAwaiter().GetResult();

    public Task AddPackageAsync(PluginDefinition definition, bool enabled) => ManageAsync(async () =>
    {
        lock (_management)
        {
            _entries.Add(definition.Manifest.Id, new Entry(definition, enabled));
            ValidateCatalog();
        }
        await ReconcileAsync();
    });

    public Task FailActivationAsync(RegisteredContribution registration, Exception error) => ManageAsync(async () =>
    {
        lock (_management)
        {
            if (!_entries.TryGetValue(registration.PluginId, out var entry) ||
                entry.Context?.Id != registration.Activation) return;
            entry.StartupError = error.Message;
        }
        await ReconcileAsync();
    });

    public Task RemovePackageAsync(string id) => ManageAsync(async () =>
    {
        Entry entry;
        lock (_management)
        {
            if (!_entries.TryGetValue(id, out entry!)) return;
            entry.Removing = true;
        }
        await ReconcileAsync();
        lock (_management)
        {
            if (entry.Retiring != null) throw new InvalidOperationException(entry.CleanupError ?? "Package is still stopping.");
            _entries.Remove(id);
            ValidateCatalog();
        }
        await ReconcileAsync();
    });

    public IReadOnlyList<string> AffectedDependents(string id)
    {
        lock (_management)
        {
            var affected = new HashSet<string>(StringComparer.Ordinal) { id };
            foreach (var entry in _ordered)
                if (entry.Context != null && entry.Manifest.Dependencies.Any(d => affected.Contains(d.Id)))
                    affected.Add(entry.Manifest.Id);
            affected.Remove(id);
            return affected.ToArray();
        }
    }

    private async Task ManageAsync(Func<Task> operation)
    {
        if (_dispatcher is not null && Environment.CurrentManagedThreadId != _dispatcherThread)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _dispatcher.Post(async _ =>
            {
                try { await ManageOnDispatcherAsync(operation); completion.SetResult(); }
                catch (Exception error) { completion.SetException(error); }
            }, null);
            await completion.Task;
        }
        else await ManageOnDispatcherAsync(operation);
    }

    private async Task ManageOnDispatcherAsync(Func<Task> operation)
    {
        await _operations.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await operation();
        }
        finally { _operations.Release(); }
    }

    private string? Validate(PluginManifest manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest.Id) || string.IsNullOrWhiteSpace(manifest.EntryType) || string.IsNullOrWhiteSpace(manifest.EntryAssembly))
            return "Missing plugin ID or entry point.";
        if (!TryVersion(manifest.Version, out _) || !TryVersion(manifest.MinHostVersion, out var min) ||
            !TryVersion(manifest.MaxHostVersion, out var max) || min > max)
            return "Invalid version or host compatibility range.";
        var host = Normalize(hostVersion);
        if (host < min || host > max) return $"Requires host {manifest.MinHostVersion} – {manifest.MaxHostVersion}.";
        if (manifest.ContributionIds == null || manifest.ContributionIds.Any(string.IsNullOrWhiteSpace) ||
            manifest.ContributionIds.Distinct(StringComparer.Ordinal).Count() != manifest.ContributionIds.Length)
            return "Invalid or duplicate declared contribution ID.";
        if (manifest.Dependencies == null) return "Invalid dependency list.";
        foreach (var dep in manifest.Dependencies)
        {
            if (dep == null || string.IsNullOrWhiteSpace(dep.Id) || !TryVersion(dep.MinVersion, out var lower) ||
                dep.MaxVersion != null && (!TryVersion(dep.MaxVersion, out var upper) || lower > upper))
                return $"Invalid dependency '{dep?.Id}'.";
        }
        return null;
    }

    private static Version Normalize(Version version) =>
        new(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));

    private static bool TryVersion(string value, out Version version)
    {
        if (Version.TryParse(value, out var parsed)) { version = Normalize(parsed); return true; }
        version = new Version(); return false;
    }

    private void ValidateCatalog()
    {
        foreach (var entry in _entries.Values)
        {
            entry.ManifestError = entry.Duplicate ? $"Duplicate plugin ID '{entry.Manifest.Id}'." : Validate(entry.Manifest);
            entry.DependencyError = null;
        }
        var contributions = _entries.Values.Where(e => e.ManifestError == null)
            .SelectMany(e => e.Manifest.ContributionIds.Select(id => (Id: id, Owner: e)));
        foreach (var group in contributions.GroupBy(c => c.Id, StringComparer.Ordinal).Where(g => g.Count() > 1).ToArray())
            foreach (var owner in group) owner.Owner.ManifestError = $"Duplicate contribution ID '{group.Key}'.";
        _ordered.Clear();
        var done = new HashSet<Entry>();
        var path = new List<Entry>();
        void Visit(Entry entry)
        {
            if (done.Contains(entry)) return;
            int cycle = path.IndexOf(entry);
            if (cycle >= 0)
            {
                var members = path.Skip(cycle).ToArray();
                var message = "Dependency cycle: " + string.Join(" -> ", members.Append(entry).Select(e => e.Manifest.Id));
                foreach (var member in members) member.ManifestError = message;
                return;
            }
            path.Add(entry);
            if (entry.Manifest.Dependencies is { } dependencies)
            {
                foreach (var dep in dependencies)
                {
                    if (dep is null || string.IsNullOrWhiteSpace(dep.Id)) continue;
                    if (!_entries.TryGetValue(dep.Id, out var target))
                    {
                        entry.DependencyError = $"Missing required plugin '{dep.Id}'.";
                        continue;
                    }
                    Visit(target);
                    if (!TryVersion(target.Manifest.Version, out var version) ||
                        TryVersion(dep.MinVersion, out var lower) && version < lower ||
                        dep.MaxVersion != null && TryVersion(dep.MaxVersion, out var upper) && version > upper)
                        entry.DependencyError = $"Incompatible dependency '{dep.Id}' ({target.Manifest.Version}).";
                }
            }
            path.RemoveAt(path.Count - 1);
            done.Add(entry);
            _ordered.Add(entry);
        }
        foreach (var entry in _entries.Values) Visit(entry);
    }

    private async Task ReconcileAsync()
    {
        bool withdrawn = false;
        lock (_management)
        {
            foreach (var entry in _ordered)
                entry.Eligible = !_disposed && !entry.Removing && entry.Enabled && entry.ManifestError == null &&
                    entry.DependencyError == null && entry.StartupError == null && entry.Retiring == null &&
                    entry.Manifest.Dependencies.All(d => _entries[d.Id].Eligible);
            foreach (var entry in _ordered.AsEnumerable().Reverse())
                if (!entry.Eligible && entry.Context != null) { Withdraw(entry); withdrawn = true; }
        }
        if (withdrawn) Notify();
        foreach (var entry in _ordered.AsEnumerable().Reverse())
            if (entry.Retiring != null) await FinishRetirementAsync(entry);
        if (_disposed) { Notify(); return; }
        foreach (var entry in _ordered)
        {
            lock (_management)
            {
                if (entry.Context != null || entry.Retiring != null || entry.Removing || !entry.Enabled ||
                    entry.ManifestError != null || entry.DependencyError != null || entry.StartupError != null) continue;
                var missing = entry.Manifest.Dependencies.FirstOrDefault(dep => _entries[dep.Id].Context == null);
                if (missing != null) { entry.CallbackError = $"Required plugin '{missing.Id}' is unavailable."; continue; }
                entry.CallbackError = null;
                Start(entry);
            }
            if (entry.Retiring != null) await FinishRetirementAsync(entry);
        }
        Notify();
    }

    private void Start(Entry entry)
    {
        var scope = new PluginActivation(entry.Manifest, settings, _dispatcher, Notify);
        try
        {
            var instance = entry.Definition.Create();
            if (instance is ExternalPluginSession external)
            {
                external.BindActivation(scope.Id);
                void Failed(Exception error) { _ = FailProviderAsync(external, error); }
                external.Faulted += Failed;
                scope.Own(new CallbackDisposable(() => external.Faulted -= Failed));
            }
            if (OfficialPackages.ActivationResourceFor(instance) is { } package) scope.Own(package);
            if (instance is IAsyncDisposable asyncResource) scope.OwnAsync(asyncResource);
            else if (instance is IDisposable resource) scope.Own(resource);
            scope.ResourceReader = OfficialPackages.ResourceReaderFor(instance);
            scope.ExternalFileReader = OfficialPackages.ExternalFileReaderFor(instance);
            instance.Activate(scope);
            attach?.Invoke(scope, instance);
            scope.Commit();
            entry.Instance = instance;
            entry.Context = scope;
        }
        catch (Exception error)
        {
            scope.Withdraw();
            entry.Retiring = scope;
            entry.StartupError = error.Message;
        }
    }

    private sealed class CallbackDisposable(Action dispose) : IDisposable
    { public void Dispose() => dispose(); }

    private static void Withdraw(Entry entry)
    {
        if (entry.Context is not { } context) return;
        entry.Context = null;
        entry.Retiring = context;
        context.Withdraw();
        foreach (var view in entry.Views.Values.ToArray()) DispatchView(entry, view with { Visible = false });
        entry.Views.Clear();
        entry.Instance = null;
        context.BeginCancellation();
    }

    private async Task FinishRetirementAsync(Entry entry)
    {
        var blocker = _ordered.FirstOrDefault(other => other != entry && other.ManifestError == null &&
            other.Retiring != null && other.Manifest.Dependencies.Any(d => d.Id == entry.Manifest.Id));
        var error = blocker is null ? await entry.Retiring!.RetireAsync(StopTimeout)
            : $"Waiting for '{blocker.Manifest.Id}' to release its resources.";
        lock (_management)
        {
            entry.CleanupError = error;
            if (error == null) entry.Retiring = null;
        }
    }

    private Entry? Owner(string contributionId) => _ordered.FirstOrDefault(e => e.Context?.Has(contributionId, out _) == true);

    public T? GetProvider<T>(string contributionId, Guid activation = default) where T : class
    {
        lock (_management)
        {
            var entry = Owner(contributionId);
            return activation == default || entry?.Context?.Id == activation ? entry?.Instance as T : null;
        }
    }

    public T? GetProvider<T>() where T : class
    {
        lock (_management)
            return _ordered.FirstOrDefault(entry => entry.Context is not null && entry.Instance is T)?.Instance as T;
    }

    public T? GetPackageProvider<T>(string id) where T : class
    {
        lock (_management)
            return _entries.TryGetValue(id, out var entry) && entry.Context is not null ? entry.Instance as T : null;
    }

    public IReadOnlyList<T> GetProviders<T>() where T : class
    {
        lock (_management) return _ordered.Where(entry => entry.Context is not null).Select(entry => entry.Instance).OfType<T>().ToArray();
    }

    public Task FailProviderAsync(object provider, Exception error) => ManageAsync(async () =>
    {
        lock (_management)
        {
            var entry = _ordered.FirstOrDefault(entry => ReferenceEquals(entry.Instance, provider) && entry.Context is not null);
            if (entry is null) return;
            entry.StartupError = error.Message;
        }
        await ReconcileAsync();
    });

    public void ReportViewFailure(string contributionId, Exception error)
    {
        lock (_management)
        {
            var entry = Owner(contributionId);
            var message = $"{contributionId}: {error.Message}";
            if (entry is null || entry.CallbackError == message) return;
            entry.CallbackError = message;
        }
        Notify();
    }

    public void SetViewVisible(string contributionId, string windowId, string? profileId, bool visible, Guid activation = default)
    {
        lock (_management)
        {
            if (Owner(contributionId) is not { Instance: IPluginViews } entry ||
                activation != default && entry.Context?.Id != activation) return;
            var key = (contributionId, windowId);
            var next = new PluginView(contributionId, windowId, profileId, visible);
            if (entry.Views.TryGetValue(key, out var current))
            {
                if (current == next) return;
                entry.Views.Remove(key);
                DispatchView(entry, current with { Visible = false });
            }
            if (!visible) return;
            entry.Views[key] = next;
            DispatchView(entry, next);
        }
    }

    public void RemoveWindow(string windowId)
    {
        lock (_management)
            foreach (var entry in _ordered)
                foreach (var view in entry.Views.Values.Where(v => v.WindowId == windowId).ToArray())
                {
                    entry.Views.Remove((view.ContributionId, view.WindowId));
                    DispatchView(entry, view with { Visible = false });
                }
    }

    private static void DispatchView(Entry entry, PluginView view)
    {
        try { (entry.Instance as IPluginViews)?.VisibilityChanged(view); }
        catch (Exception error) { entry.CallbackError = error.Message; }
    }

    public async ValueTask<PluginCommandResult> ExecuteAsync(string contributionId, JsonNode? arguments = null,
        CancellationToken cancellation = default, Guid activation = default)
    {
        IPluginCommands commands;
        CancellationTokenSource linked;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_management)
        {
            var entry = Owner(contributionId);
            if (entry?.Instance is not IPluginCommands handler || entry.Context is not { } context ||
                activation != default && context.Id != activation ||
                !context.Has(contributionId, out var kind) || kind is not (ContributionKind.Command or ContributionKind.Hotkey or ContributionKind.TrayCommand))
                return new(false, $"Command '{contributionId}' is unavailable.");
            commands = handler;
            linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, context.Lifetime);
            context.Track(finished.Task);
        }
        using (linked)
        {
            try
            {
                linked.Token.ThrowIfCancellationRequested();
                var result = await commands.ExecuteAsync(contributionId, arguments?.DeepClone(), linked.Token);
                return linked.IsCancellationRequested ? new(false, "Cancelled.") : result with { Value = result.Value?.DeepClone() };
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested) { return new(false, "Cancelled."); }
            catch (Exception error) { return new(false, error.Message); }
            finally { finished.SetResult(); }
        }
    }

    private void Notify()
    {
        if (_dispatcher == null || Environment.CurrentManagedThreadId == _dispatcherThread) { NotifyObservers(); return; }
        if (Interlocked.Exchange(ref _notificationQueued, 1) != 0) return;
        _dispatcher.Post(_ => { Interlocked.Exchange(ref _notificationQueued, 0); NotifyObservers(); }, null);
    }

    private void NotifyObservers()
    {
        if (Changed is not { } observers) return;
        foreach (Action observer in observers.GetInvocationList())
        {
            try { observer(); }
            catch (Exception error) when (error is not OutOfMemoryException) { System.Diagnostics.Trace.TraceError(error.ToString()); }
        }
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        await ManageAsync(async () =>
        {
            _disposed = true;
            await ReconcileAsync();
        });
    }
}
