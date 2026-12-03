using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BrimDeck.PluginSdk;

public sealed record PluginMessage
{
    public int V { get; init; } = 1;
    public required string Type { get; init; }
    public string? RequestId { get; init; }
    public string? ActivationId { get; init; }
    public string? PageInstanceId { get; init; }
    public long Generation { get; init; }
    public long Sequence { get; init; }
    public JsonNode? Payload { get; init; }
    public string? Error { get; init; }
}

public static class PluginWire
{
    // A caller must serialize writes to each stream. Reads have one owner per direction.
    public static async Task WriteAsync(Stream stream, PluginMessage message, CancellationToken cancellation = default)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, PluginJson.Options);
        if (bytes.Length > PluginLimits.MessageBytes) throw new PluginException("message-too-large", "Message exceeds 1 MiB.");
        var header = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, cancellation);
        await stream.WriteAsync(bytes, cancellation);
        await stream.FlushAsync(cancellation);
    }

    public static async Task<PluginMessage?> ReadAsync(Stream stream, CancellationToken cancellation = default)
    {
        var header = new byte[4];
        int count = await stream.ReadAsync(header.AsMemory(0, 1), cancellation);
        if (count == 0) return null;
        await stream.ReadExactlyAsync(header.AsMemory(1), cancellation);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 1 || length > PluginLimits.MessageBytes) throw new PluginException("message-too-large", "Invalid message length.");
        var bytes = new byte[length]; await stream.ReadExactlyAsync(bytes, cancellation);
        PluginMessage message;
        try { message = JsonSerializer.Deserialize<PluginMessage>(bytes, PluginJson.Options) ?? throw new JsonException(); }
        catch (JsonException) { throw new PluginException("invalid-message", "Malformed protocol message."); }
        if (message.V != 1 || string.IsNullOrWhiteSpace(message.Type)) throw new PluginException("incompatible-protocol", "Unsupported wire protocol.");
        return message;
    }
}
