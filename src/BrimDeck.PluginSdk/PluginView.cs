using System.Text.Json;
using System.Text.Json.Nodes;

namespace BrimDeck.PluginSdk;

public sealed record PluginViewDescriptor
{
    public required string Type { get; init; }
    public string? Entry { get; init; }
    public int BridgeVersion { get; init; } = 1;
    public double? PreferredWidth { get; init; }
    public double? PreferredHeight { get; init; }
}

public sealed record PluginViewEvent(string ContributionId, string ViewInstanceId, string Event,
    JsonNode? Payload = null, long Generation = 0);

public sealed partial class PluginContext
{
    private sealed class ViewState { public JsonNode State = new JsonObject(); public long Sequence, Generation; }
    private readonly Dictionary<string, ViewState> _views = [];
    private ViewState GetView(string id) { if (!_views.TryGetValue(id, out var value)) _views[id] = value = new(); return value; }
    internal void BeginView(string id, long generation) { lock (_views) { var view = GetView(id); view.Generation = Math.Max(generation, view.Generation); } }
    internal void EndView(string id) { lock (_views) _views.Remove(id); }
    internal (JsonNode State, long Sequence) ViewSnapshot(string id) { lock (_views) { if(!_views.TryGetValue(id,out var view))throw new PluginException("view-closed","View instance is retired.");return (view.State.DeepClone(),view.Sequence); } }

    public async Task UpdateViewAsync(string instance, long generation, JsonNode state, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var copy = state.DeepClone();
        await _updates.WaitAsync(cancellation);
        try
        {
            PluginMessage message;
            lock (_views)
            {
                if (!_views.TryGetValue(instance, out var view) || generation < view.Generation) return;
                message = new() { Type="view-state",PageInstanceId=instance,Generation=generation,Sequence=view.Sequence+1,Payload=copy };
                // Reserve envelope space for the activation and request metadata before committing state.
                if (JsonSerializer.SerializeToUtf8Bytes(message,PluginJson.Options).Length > PluginLimits.MessageBytes-1024)
                    throw new PluginException("message-too-large","View state exceeds the message limit.");
                view.State=copy.DeepClone(); view.Generation=generation; view.Sequence=message.Sequence;
            }
            await _send(message,cancellation);
        }
        finally { _updates.Release(); }
    }
}
