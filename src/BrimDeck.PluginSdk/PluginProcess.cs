using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BrimDeck.PluginSdk;

public sealed record PluginPageEvent(string ContributionId, string PageInstanceId, string Event,
    string? ControlId = null, string? Value = null, long Generation = 0);
public sealed record PluginControlUpdate(string Id, string? Value = null, bool Append = false, bool? Enabled = null)
{
    public string? Tone { get; init; }
    public bool? Visible { get; init; }
}

public abstract class PluginBase
{
    public virtual Task InitializeAsync(PluginContext context, CancellationToken cancellation) => Task.CompletedTask;
    public virtual Task<JsonNode?> ExecuteAsync(string command, JsonNode? arguments, CancellationToken cancellation) => Task.FromResult<JsonNode?>(null);
    public virtual Task PageAsync(PluginPageEvent page, CancellationToken cancellation) => Task.CompletedTask;
    public virtual Task ViewAsync(PluginViewEvent view, CancellationToken cancellation) => Task.CompletedTask;
    public virtual Task StopAsync() => Task.CompletedTask;
}

public sealed partial class PluginContext
{
    private readonly Func<string, JsonNode?, CancellationToken, Task<JsonNode?>> _request;
    private readonly Func<PluginMessage, CancellationToken, Task> _send;
    private sealed class PageState
    { public JsonObject Values = new(), Enabled = new(), Tones = new(), Visible = new(); public long Sequence, Generation; }
    private readonly Dictionary<string, PageState> _pages = [];
    private readonly SemaphoreSlim _updates = new(1);
    internal PluginContext(Func<string, JsonNode?, CancellationToken, Task<JsonNode?>> request, Func<PluginMessage, CancellationToken, Task> send)
    { _request = request; _send = send; }

    public async Task<JsonObject> ReadSettingsAsync(CancellationToken cancellation = default) =>
        await _request("settings-read", null, cancellation) as JsonObject ?? new();
    public Task WriteSettingsAsync(JsonObject value, CancellationToken cancellation = default) => _request("settings-write", value, cancellation);
    public async Task<string?> ReadCredentialAsync(string key, CancellationToken cancellation = default) =>
        (await _request("credential-read", new JsonObject { ["key"] = key }, cancellation))?.GetValue<string>();
    public Task WriteCredentialAsync(string key, string? value, CancellationToken cancellation = default) =>
        _request("credential-write", new JsonObject { ["key"] = key, ["value"] = value }, cancellation);
    public Task LogAsync(string category, string diagnosticId, CancellationToken cancellation = default) =>
        _request("log", new JsonObject { ["category"] = category, ["diagnosticId"] = diagnosticId }, cancellation);
    public Task ShowPageAsync(string contributionId, string? focusControl = null, CancellationToken cancellation = default) =>
        _request("show-page", new JsonObject { ["id"] = contributionId, ["focus"] = focusControl }, cancellation);
    public Task TogglePageAsync(string contributionId, CancellationToken cancellation = default) =>
        _request("show-page", new JsonObject { ["id"] = contributionId, ["toggle"] = true }, cancellation);
    public Task ShowSettingsAsync(string contributionId, CancellationToken cancellation = default) =>
        _request("show-settings", new JsonObject { ["id"] = contributionId }, cancellation);
    public Task CopyAsync(string text, CancellationToken cancellation = default) => _request("clipboard-write", JsonValue.Create(text), cancellation);

    public async Task UpdateAsync(string pageInstanceId, long generation, IEnumerable<PluginControlUpdate> controls, CancellationToken cancellation = default)
    {
        var changes = controls.ToArray();
        if (changes.Length > PluginLimits.Controls || changes.Any(change => string.IsNullOrWhiteSpace(change.Id) ||
            change.Tone is not (null or "neutral" or "positive" or "negative" or "muted")))
            throw new PluginException("invalid-message", "Invalid presentation update.");
        await _updates.WaitAsync(cancellation);
        try
        {
            long sequence;
            lock (_pages)
            {
                var page = GetPage(pageInstanceId);
                if (generation < page.Generation) return;
                page.Generation = generation;
                foreach (var change in changes)
                {
                    if (change.Value is { } value) page.Values[change.Id] = change.Append ? (page.Values[change.Id]?.GetValue<string>() ?? "") + value : value;
                    if (change.Enabled is { } enabled) page.Enabled[change.Id] = enabled;
                    if (change.Tone is { } tone) page.Tones[change.Id] = tone;
                    if (change.Visible is { } visible) page.Visible[change.Id] = visible;
                }
                sequence = ++page.Sequence;
            }
            await _send(new() { Type = "state", PageInstanceId = pageInstanceId, Generation = generation, Sequence = sequence,
                Payload = JsonSerializer.SerializeToNode(changes, PluginJson.Options) }, cancellation);
        }
        finally { _updates.Release(); }
    }
    private PageState GetPage(string id)
    { if (!_pages.TryGetValue(id, out var state)) _pages[id] = state = new(); return state; }
    internal void BeginPage(string id, long generation)
    { lock (_pages) { var page = GetPage(id); page.Generation = Math.Max(page.Generation, generation); } }
    internal (JsonObject Values, long Sequence) Snapshot(string id)
    {
        lock (_pages)
        {
            var page = GetPage(id); var values = (JsonObject)page.Values.DeepClone();
            values["$enabled"] = page.Enabled.DeepClone();
            values["$tones"] = page.Tones.DeepClone(); values["$visible"] = page.Visible.DeepClone();
            return (values, page.Sequence);
        }
    }
}

public static class PluginProcess
{
    // Launch credentials are inherited only by the host-created process, never command-line arguments.
    public static async Task RunAsync(PluginBase plugin, CancellationToken cancellation = default)
    {
        var pipeName = Environment.GetEnvironmentVariable("BRIMDECK_PIPE") ?? throw new InvalidOperationException("Launch this plugin from BrimDeck.");
        var token = Environment.GetEnvironmentVariable("BRIMDECK_TOKEN") ?? throw new InvalidOperationException("Missing launch token.");
        var activation = Environment.GetEnvironmentVariable("BRIMDECK_ACTIVATION") ?? throw new InvalidOperationException("Missing activation.");
        Environment.SetEnvironmentVariable("BRIMDECK_TOKEN", null);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(5000, lifetime.Token);
        using var writes = new SemaphoreSlim(1);
        var pending = new ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>>();
        var executing = new ConcurrentDictionary<string, CancellationTokenSource>();
        var viewOperations = new ConcurrentDictionary<string, SemaphoreSlim>();
        var tasks = new ConcurrentDictionary<long, Task>();
        long ordinal = 0;
        async Task Send(PluginMessage message, CancellationToken ct)
        {
            await writes.WaitAsync(ct);
            try { await PluginWire.WriteAsync(pipe, message with { ActivationId = activation }, ct); }
            finally { writes.Release(); }
        }
        async Task<JsonNode?> Request(string type, JsonNode? payload, CancellationToken ct)
        {
            var id = "p-" + Interlocked.Increment(ref ordinal);
            var completion = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending[id] = completion;
            try
            {
                await Send(new() { Type = type, RequestId = id, Payload = payload }, ct);
                return await completion.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            }
            finally { pending.TryRemove(id, out _); }
        }
        var context = new PluginContext(Request, Send);
        await Send(new() { Type = "hello", Payload = new JsonObject { ["token"] = token, ["pid"] = Environment.ProcessId, ["protocol"] = 1 } }, lifetime.Token);
        var welcome = await PluginWire.ReadAsync(pipe, lifetime.Token);
        if (welcome?.Type != "welcome" || welcome.ActivationId != activation) throw new PluginException("handshake-failed", "Host rejected the plugin handshake.");

        async Task Handle(PluginMessage message)
        {
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            string id = message.RequestId ?? "";
            if (!executing.TryAdd(id, operation)) return;
            SemaphoreSlim? viewGate=null;bool ownsViewGate=false;
            try
            {
                if(message.Type is "view-event" or "view-snapshot" or "view-closed" && message.PageInstanceId is {} viewId)
                {viewGate=viewOperations.GetOrAdd(viewId,_=>new(1));await viewGate.WaitAsync(operation.Token);ownsViewGate=true;}
                JsonNode? result; long responseSequence = 0;
                switch (message.Type)
                {
                    case "initialize": await plugin.InitializeAsync(context, operation.Token); result = null; break;
                    case "command": result = await plugin.ExecuteAsync(message.Payload?["id"]?.GetValue<string>() ?? "", message.Payload?["arguments"], operation.Token); break;
                    case "view-closed":
                        var closing = message.Payload?.Deserialize<PluginViewEvent>(PluginJson.Options) ?? throw new PluginException("invalid-message", "Missing view closure.");
                        if (closing.ViewInstanceId != message.PageInstanceId || closing.Generation != message.Generation || closing.Event != "closed") throw new PluginException("invalid-message", "View closure routing mismatch.");
                        try { await plugin.ViewAsync(closing, operation.Token); }
                        finally { context.EndView(closing.ViewInstanceId); }
                        result = null; break;
                    case "view-event":
                    case "view-snapshot":
                        var view = message.Payload?.Deserialize<PluginViewEvent>(PluginJson.Options) ?? throw new PluginException("invalid-message", "Missing view event.");
                        if (view.ViewInstanceId != message.PageInstanceId || view.Generation != message.Generation) throw new PluginException("invalid-message", "View routing mismatch.");
                        context.BeginView(view.ViewInstanceId, view.Generation);
                        await plugin.ViewAsync(view, operation.Token);
                        var viewSnapshot = context.ViewSnapshot(view.ViewInstanceId);
                        result=viewSnapshot.State; responseSequence=viewSnapshot.Sequence; break;
                    case "page-event":
                    case "snapshot":
                        var page = message.Payload?.Deserialize<PluginPageEvent>(PluginJson.Options) ?? throw new PluginException("invalid-message", "Missing page event.");
                        if (page.PageInstanceId != message.PageInstanceId || page.Generation != message.Generation) throw new PluginException("invalid-message", "Page routing mismatch.");
                        context.BeginPage(page.PageInstanceId, page.Generation);
                        await plugin.PageAsync(page, operation.Token);
                        var snapshot = context.Snapshot(page.PageInstanceId);
                        result = snapshot.Values; responseSequence = snapshot.Sequence; break;
                    default: throw new PluginException("unsupported-message", "Unknown host request.");
                }
                await Send(message with { Type = "result", Payload = result, Error = null,
                    Sequence = responseSequence }, lifetime.Token);
            }
            catch (Exception error) when (!lifetime.IsCancellationRequested)
            {
                // Arbitrary exception text may contain API keys or user text; expose only stable categories.
                await Send(message with { Type = "result", Payload = null, Error = error is PluginException fault ? fault.Code : error is OperationCanceledException ? "cancelled" : "plugin-error" }, lifetime.Token);
            }
            finally
            {
                if(ownsViewGate)viewGate!.Release();
                if(message.Type=="view-closed"&&message.PageInstanceId is{} retired)viewOperations.TryRemove(retired,out _);
                executing.TryRemove(id, out _);
            }
        }

        try
        {
            while (!lifetime.IsCancellationRequested && await PluginWire.ReadAsync(pipe, lifetime.Token) is { } message)
            {
                if (message.ActivationId != activation) continue;
                if (message.Type == "result")
                {
                    if (message.RequestId is { } response && pending.TryGetValue(response, out var completion))
                    {
                        if (message.Error is { } error) completion.TrySetException(new PluginException(error, error));
                        else completion.TrySetResult(message.Payload);
                    }
                }
                else if (message.Type == "cancel")
                { if (message.RequestId is { } request && executing.TryGetValue(request, out var active)) await active.CancelAsync(); }
                else if (message.Type == "stop") break;
                else
                {
                    long key = Interlocked.Increment(ref ordinal);
                    var task = Handle(message); tasks[key] = task;
                    _ = task.ContinueWith(_ => tasks.TryRemove(key, out var ignored), TaskScheduler.Default);
                }
            }
        }
        finally
        {
            await lifetime.CancelAsync();
            foreach (var completion in pending.Values) completion.TrySetCanceled();
            try { await Task.WhenAll(tasks.Values).WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            await plugin.StopAsync().WaitAsync(TimeSpan.FromSeconds(2));
        }
    }
}
