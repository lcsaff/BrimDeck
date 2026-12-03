using BrimDeck.Protocol;

namespace BrimDeck.DesktopContracts;

// The pipe sends Reply immediately. When Waiting is true it sends Result as a second frame.
// Abandoned releases a wait when the client disconnects or its registration is withdrawn.
public sealed record NoticePipeReply(NoticeMessage Reply, Task<NoticeMessage>? Result = null, Action? Abandoned = null);

// A dependency keeps both registrations alive for a request and its optional result frame.
public sealed record PipeDependency(string MessageType, string UnavailableReason);

public sealed record PipeRoutes(IReadOnlyList<string> MessageTypes)
{
    public Func<NoticeMessage, string?>? Validate { get; init; }
    public Func<NoticeMessage, PipeDependency?>? Dependency { get; init; }
    public IReadOnlyDictionary<string, string>? UnavailablePeers { get; init; }
}

public interface INoticeMessageHandler
{
    PipeRoutes Routes { get; }
    Task<NoticePipeReply> HandleAsync(NoticeMessage message, CancellationToken cancellation);
}
