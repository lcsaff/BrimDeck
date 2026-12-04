using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.PluginContracts;
using BrimDeck.PluginSdk;
using Microsoft.Win32.SafeHandles;

namespace BrimDeck.PluginHost;

public interface IExternalPluginServices
{
    Task<JsonNode?> RequestAsync(string packageId, string type, JsonNode? payload, CancellationToken cancellation);
}

public sealed class ExternalPluginSession : IOfficialPlugin, IPluginCommands, IPluginViews, IAsyncDisposable
{
    private readonly PluginSdk.PluginManifest _manifest;
    private readonly string _directory;
    private readonly IExternalPluginServices? _services;
    private readonly TimeSpan _requestTimeout;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _writes = new(1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<PluginMessage>> _requests = new();
    private NamedPipeServerStream? _pipe;
    private Process? _process;
    private Task? _startup, _reader, _disposal;
    private IPluginContext _context = null!;
    private string _activation = Guid.NewGuid().ToString("N");
    private long _ordinal;
    private bool _stopping;
    private int _failed;

    public ExternalPluginSession(PluginSdk.PluginManifest manifest, string directory, IExternalPluginServices? services = null, TimeSpan? requestTimeout = null)
    { _manifest = manifest; _directory = Path.GetFullPath(directory); _services = services; _requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(30); }

    public int? ProcessId { get { lock (_gate) return _process?.Id; } }
    public event Action<Exception>? Faulted;
    public event Action<PluginMessage>? StateReceived;
    public event Action? Stopped;
    public PluginSdk.PluginManifest Manifest => _manifest;
    public string PackageDirectory => _directory;
    private readonly Dictionary<string, (string Contribution, long Generation)> _viewInstances = new(StringComparer.Ordinal);
    internal void BindActivation(Guid activation) { if (_startup is null) _activation = activation.ToString("N"); }
    public Task WarmupAsync(CancellationToken cancellation = default) => EnsureStartedAsync().WaitAsync(cancellation);

    public static PluginDefinition Definition(PluginSdk.PluginManifest manifest, string directory, IExternalPluginServices? services = null, TimeSpan? requestTimeout = null, ExternalPluginSession? prepared = null)
    {
        manifest.Validate();
        var contract = new PluginContracts.PluginManifest(manifest.Id, manifest.Version, "0.0", "9999.0", manifest.Entry, "external-process",
            manifest.Contributions.Select(c => c.Id).ToArray(), []) { Name = manifest.Name, NameEn = manifest.Name };
        return new(contract, () => Interlocked.Exchange(ref prepared, null) ?? new ExternalPluginSession(manifest, directory, services, requestTimeout));
    }

    public void Activate(IPluginContext context)
    {
        _context = context;
        context.Own(context.Lifetime.Register(() => { _ = DisposeAsync(); }));
        foreach (var item in _manifest.Contributions)
        {
            var kind = Enum.Parse<ContributionKind>(item.Kind, true);
            context.Register(new(item.Id, kind, item.Title) { Gesture = item.Gesture, GestureSetting = item.Kind == "hotkey" ? "hotkey." + item.Id : null });
        }
    }

    private Task EnsureStartedAsync()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            return _startup ??= StartAsync();
        }
    }

    private async Task StartAsync()
    {
        try
        {
            string pipeName = "BrimDeck.Plugin." + Guid.NewGuid().ToString("N");
            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var start = new ProcessStartInfo(Path.Combine(_directory, _manifest.Entry.Replace('/', Path.DirectorySeparatorChar)))
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = _directory,
                RedirectStandardError = true, RedirectStandardOutput = true
            };
            start.Environment["BRIMDECK_PIPE"] = pipeName;
            start.Environment["BRIMDECK_TOKEN"] = token;
            start.Environment["BRIMDECK_ACTIVATION"] = _activation;
            _process = Process.Start(start) ?? throw new PluginException("handshake-failed", "Could not start plugin process.");
            _ = _process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, _lifetime.Token);
            _ = _process.StandardError.BaseStream.CopyToAsync(Stream.Null, _lifetime.Token);
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            handshake.CancelAfter(TimeSpan.FromSeconds(5));
            var connection = _pipe.WaitForConnectionAsync(handshake.Token);
            var exit = _process.WaitForExitAsync(handshake.Token);
            if (await Task.WhenAny(connection, exit) == exit) throw new PluginException("handshake-failed", "Plugin exited before connecting.");
            await connection;
            if (OperatingSystem.IsWindows() && (!GetNamedPipeClientProcessId(_pipe.SafePipeHandle, out var pid) || pid != _process.Id))
                throw new PluginException("handshake-failed", "Unexpected pipe client process.");
            var hello = await PluginWire.ReadAsync(_pipe, handshake.Token);
            var suppliedToken = hello?.Payload?["token"]?.GetValue<string>() ?? "";
            if (hello?.Type != "hello" || hello.ActivationId != _activation || hello.Payload?["pid"]?.GetValue<int>() != _process.Id ||
                hello.Payload?["protocol"]?.GetValue<int>() != 1 ||
                !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(suppliedToken), Encoding.UTF8.GetBytes(token)))
                throw new PluginException("handshake-failed", "Plugin authentication or protocol negotiation failed.");
            await SendAsync(new() { Type = "welcome" }, handshake.Token);
            _reader = ReadAsync();
            await RequestCoreAsync(new() { Type = "initialize" }, TimeSpan.FromSeconds(5), _lifetime.Token);
        }
        catch (Exception error)
        {
            if (!_stopping) Fail(error is PluginException ? error : new PluginException("handshake-failed", "Plugin startup failed."));
            Kill(); throw;
        }
    }

    private async Task ReadAsync()
    {
        try
        {
            while (await PluginWire.ReadAsync(_pipe!, _lifetime.Token) is { } message)
            {
                if (message.ActivationId != _activation) continue;
                if (message.Type == "result")
                { if (message.RequestId is { } id && _requests.TryGetValue(id, out var completion)) completion.TrySetResult(message); }
                else if (message.Type == "state")
                {
                    if (!_stopping) StateReceived?.Invoke(message);
                }
                else if(message.Type == "view-state")
                {
                    bool current;
                    lock(_gate) current=message.PageInstanceId is {} instance && _viewInstances.TryGetValue(instance,out var binding) && binding.Generation==message.Generation;
                    if(!_stopping && current && message.Sequence>0) StateReceived?.Invoke(message);
                }
                else if (message.RequestId is not null) _ = HandleServiceAsync(message);
            }
            if (!_stopping) Fail(new PluginException("process-exited", "Plugin process disconnected."));
        }
        catch (Exception) when (_stopping || _lifetime.IsCancellationRequested) { }
        catch (Exception) { Fail(new PluginException("protocol-failed", "Plugin transport failed.")); }
    }

    private async Task HandleServiceAsync(PluginMessage request)
    {
        if (_stopping) return;
        using var scoped = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, _context.Lifetime);
        try
        {
            JsonNode? result;
            if (request.Type == "show-settings" && !_manifest.Contributions.Any(c => c.Id == request.Payload?["id"]?.GetValue<string>() && c.Kind == "settings"))
                throw new PluginException("invalid-message", "Settings contribution is not owned by this plugin.");
            if (request.Type == "settings-read") result = _context.ReadSettings(null);
            else if (request.Type == "settings-write") { _context.WriteSettings(null, request.Payload); result = null; }
            else if (_services is not null) result = await _services.RequestAsync(_manifest.Id, request.Type, request.Payload, scoped.Token);
            else throw new PluginException("unsupported-message", "Host service unavailable.");
            await SendAsync(request with { Type = "result", Payload = result, Error = null }, _lifetime.Token);
        }
        catch (Exception error) when (!_stopping)
        {
            try { await SendAsync(request with { Type = "result", Payload = null, Error = error is PluginException fault ? fault.Code : "host-service-failed" }, _lifetime.Token); }
            catch { }
        }
    }

    private async Task SendAsync(PluginMessage message, CancellationToken cancellation)
    {
        await _writes.WaitAsync(cancellation);
        try { await PluginWire.WriteAsync(_pipe!, message with { ActivationId = _activation }, cancellation); }
        finally { _writes.Release(); }
    }

    private async Task<PluginMessage> RequestCoreAsync(PluginMessage request, TimeSpan timeout, CancellationToken cancellation,bool retireOnTimeout=true)
    {
        string id = "h-" + Interlocked.Increment(ref _ordinal);
        var completion = new TaskCompletionSource<PluginMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _requests[id] = completion;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _lifetime.Token);
        try
        {
            await SendAsync(request with { RequestId = id }, linked.Token);
            var result = await completion.Task.WaitAsync(timeout, linked.Token);
            if (result.Error is { } error) throw new PluginException(error, error);
            return result;
        }
        catch (OperationCanceledException) when (retireOnTimeout && !_stopping && !_lifetime.IsCancellationRequested)
        {
            // Give a cooperative plugin time to acknowledge cancellation. A stuck plugin is
            // retired so an ignored cancellation cannot retain work indefinitely.
            try
            {
                using var cancelTimeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                await SendAsync(new() { Type = "cancel", RequestId = id }, cancelTimeout.Token);
                await completion.Task.WaitAsync(cancelTimeout.Token);
            }
            catch { Fail(new PluginException("cancel-timeout", "Plugin did not acknowledge cancellation.")); Kill(); }
            throw;
        }
        catch (TimeoutException)
        { if(retireOnTimeout){Fail(new PluginException("request-timeout", "Plugin request timed out.")); Kill();} throw; }
        finally { _requests.TryRemove(id, out _); }
    }

    public async ValueTask<PluginCommandResult> ExecuteAsync(string contributionId, JsonNode? arguments, CancellationToken cancellation)
    {
        await EnsureStartedAsync().WaitAsync(cancellation);
        var result = await RequestCoreAsync(new() { Type = "command", Payload = new JsonObject { ["id"] = contributionId, ["arguments"] = arguments?.DeepClone() } }, _requestTimeout, cancellation);
        return new(true, Value: result.Payload);
    }

    public async Task<JsonObject> PageAsync(PluginPageEvent page, CancellationToken cancellation = default)
        => (await PageMessageAsync(page, cancellation)).Payload as JsonObject ?? new();

    public async Task<PluginMessage> PageMessageAsync(PluginPageEvent page, CancellationToken cancellation = default)
    {
        if (!_manifest.Contributions.Any(c => c.Id == page.ContributionId && c.Kind is "page" or "settings" && c.View?.Type != "web"))
            throw new PluginException("invalid-message", "Page is not owned by this plugin.");
        await EnsureStartedAsync().WaitAsync(cancellation);
        var result = await RequestCoreAsync(new()
        {
            Type = page.Event == "snapshot" ? "snapshot" : "page-event", PageInstanceId = page.PageInstanceId, Generation = page.Generation,
            Payload = JsonSerializer.SerializeToNode(page, PluginJson.Options)
        }, _requestTimeout, cancellation);
        return result;
    }

    public async Task<PluginMessage> ViewMessageAsync(PluginViewEvent view, CancellationToken cancellation = default)
    {
        if(!_manifest.Contributions.Any(c=>c.Id==view.ContributionId&&c.View?.Type=="web"&&c.Kind is "page" or "settings") ||
            string.IsNullOrWhiteSpace(view.ViewInstanceId)||view.ViewInstanceId.Length>128||view.Generation<0||
            !System.Text.RegularExpressions.Regex.IsMatch(view.Event??"", "^[a-zA-Z][a-zA-Z0-9_.-]{0,127}$"))
            throw new PluginException("invalid-message","Invalid custom view route or event.");
        lock(_gate)
        {
            if(_viewInstances.TryGetValue(view.ViewInstanceId,out var prior) && (prior.Contribution!=view.ContributionId || view.Generation<prior.Generation))
                throw new PluginException("invalid-message","Custom view instance belongs to another contribution or generation.");
            _viewInstances[view.ViewInstanceId]=(view.ContributionId,view.Generation);
        }
        await EnsureStartedAsync().WaitAsync(cancellation);
        lock(_gate)
            if(!_viewInstances.TryGetValue(view.ViewInstanceId,out var current)||current.Contribution!=view.ContributionId||current.Generation!=view.Generation)
                throw new PluginException("view-closed","Custom view was retired or superseded during startup.");
        return await RequestCoreAsync(new(){Type=view.Event=="snapshot"?"view-snapshot":"view-event",PageInstanceId=view.ViewInstanceId,
            Generation=view.Generation,Payload=JsonSerializer.SerializeToNode(view,PluginJson.Options)},_requestTimeout,cancellation);
    }
    public async Task ReleaseViewAsync(string instance)
    {
        (string Contribution,long Generation) binding;
        Task? startup;
        lock(_gate) { if(!_viewInstances.Remove(instance,out binding)||_stopping||_startup is null)return;startup=_startup; }
        try
        {
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);deadline.CancelAfter(TimeSpan.FromSeconds(2));
            await startup.WaitAsync(deadline.Token);
            var closed=new PluginViewEvent(binding.Contribution,instance,"closed",Generation:binding.Generation);
            await RequestCoreAsync(new(){Type="view-closed",PageInstanceId=instance,Generation=binding.Generation,
                Payload=JsonSerializer.SerializeToNode(closed,PluginJson.Options)},TimeSpan.FromSeconds(2),deadline.Token,retireOnTimeout:false);
        }
        catch(Exception error) when(error is not OutOfMemoryException) { /* Retirement must not keep a closing window alive. */ }
    }

    public void VisibilityChanged(PluginView view)
    {
        // Visibility tracking alone must not launch a process for a compact descriptor.
        if (_startup is null || !_manifest.Contributions.Any(c => c.Id == view.ContributionId && c.Kind is "page" or "settings")) return;
        _ = SendVisibilityAsync(view);
    }
    private async Task SendVisibilityAsync(PluginView view)
    { try { await PageAsync(new(view.ContributionId, view.WindowId, view.Visible ? "visible" : "hidden"), _lifetime.Token); } catch { } }

    private void Fail(Exception error)
    {
        if (_stopping || Interlocked.Exchange(ref _failed, 1) != 0) return;
        foreach (var request in _requests.Values) request.TrySetException(error);
        Faulted?.Invoke(error);
    }

    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _stopping = true;
            Stopped?.Invoke();
            return new(_disposal ??= StopAsync());
        }
    }
    private async Task StopAsync()
    {
        try
        {
            if (_pipe?.IsConnected == true)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                try { await SendAsync(new() { Type = "stop" }, timeout.Token); } catch { }
            }
            await _lifetime.CancelAsync();
            foreach (var request in _requests.Values) request.TrySetCanceled();
            if (_process is { } process)
            {
                try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); } catch { Kill(); }
                try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            }
            _pipe?.Dispose();
            if (_reader is { } reader) { try { await reader; } catch { } }
            if (_startup is { } startup) { try { await startup; } catch { } }
        }
        finally { _process?.Dispose(); StateReceived = null; }
    }
    private void Kill() { try { if (_process is { HasExited: false }) _process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);
}
