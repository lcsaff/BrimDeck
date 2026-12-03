using BrimDeck.DesktopContracts;
using BrimDeck.Protocol;

namespace BrimDeck.Native;

// The transport lives as long as at least one registration. Each handler can stop independently,
// including between the acceptance frame and a client's final answer.
internal sealed class SharedNoticePipe(string? name = null, Action<Exception>? failed = null) : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Registration> _routes = new(StringComparer.Ordinal);
    private NoticePipeServer? _listener;
    private bool _disposed;
    public bool Listening { get { lock (_gate) return _listener is not null; } }
    public string? Error { get { lock (_gate) return _listener?.Error; } }

    public IDisposable Register(PipeRoutes routes, Func<NoticeMessage, CancellationToken, Task<NoticePipeReply>> handler)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var types = routes.MessageTypes;
            if (types.Count == 0 || types.Distinct(StringComparer.Ordinal).Count() != types.Count || types.Any(_routes.ContainsKey))
                throw new InvalidOperationException("A message type already has a handler or the registration is empty.");
            var registration = new Registration(this, routes, handler);
            foreach (var type in types) _routes.Add(type, registration);
            if (_listener == null)
            {
                _listener = new NoticePipeServer(DispatchAsync, name) { Failed = failed };
                _listener.Start();
            }
            return registration;
        }
    }

    private sealed class Registration(SharedNoticePipe owner, PipeRoutes routes, Func<NoticeMessage, CancellationToken, Task<NoticePipeReply>> handler) : IDisposable
    {
        public readonly PipeRoutes Routes = routes;
        public readonly CancellationTokenSource Stop = new();
        public volatile bool Retired;
        public readonly Func<NoticeMessage, CancellationToken, Task<NoticePipeReply>> Handle = handler;
        public void Dispose() => owner.Remove(this);
    }

    private void Remove(Registration registration)
    {
        lock (_gate)
        {
            var types = _routes.Where(pair => pair.Value == registration).Select(pair => pair.Key).ToArray();
            if (types.Length == 0) return;
            registration.Retired = true;
            foreach (var type in types) _routes.Remove(type);
            if (_routes.Count == 0) { _listener?.Dispose(); _listener = null; }
        }
        try { registration.Stop.Cancel(); }
        finally { registration.Stop.Dispose(); }
    }

    private async Task<NoticePipeReply> DispatchAsync(NoticeMessage message)
    {
        NoticePipeReply Refuse(string reason) => new(NoticeProtocol.Reply(NoticeResults.Rejected, reason, message.EventId));
        Registration route;
        Registration? dependency = null;
        CancellationTokenSource call;
        lock (_gate)
        {
            if (message.Type is null || !_routes.TryGetValue(message.Type, out route!))
            {
                foreach (var provider in _routes.Values)
                    if (message.Type is not null && provider.Routes.UnavailablePeers?.TryGetValue(message.Type, out var reason) == true)
                        return Refuse(reason);
                return Refuse("unknown-type");
            }
        }

        // Package callbacks can normalize a frame before selecting a dependency. Never call plugin code under the route lock.
        if (route.Routes.Validate?.Invoke(message) is { } problem) return Refuse(problem);
        var required = route.Routes.Dependency?.Invoke(message);
        lock (_gate)
        {
            if (route.Retired) return Refuse("service-unavailable");
            if (required != null && !_routes.TryGetValue(required.MessageType, out dependency))
                return Refuse(required.UnavailableReason);
            call = dependency != null ? CancellationTokenSource.CreateLinkedTokenSource(route.Stop.Token, dependency.Stop.Token)
                : CancellationTokenSource.CreateLinkedTokenSource(route.Stop.Token);
        }

        var token = call.Token;
        Task<NoticePipeReply>? work = null;
        try
        {
            work = route.Handle(message, token);
            var answer = await work.WaitAsync(token).ConfigureAwait(false);
            if (token.IsCancellationRequested || route.Retired || dependency?.Retired == true) { answer.Abandoned?.Invoke(); call.Dispose(); return Refuse("service-unavailable"); }
            if (answer.Result == null) { call.Dispose(); return answer; }
            return new(answer.Reply, AwaitResult(answer, call, message.EventId, route, dependency), () =>
            {
                try { call.Cancel(); } catch (ObjectDisposedException) { }
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A handler may complete after its registration was withdrawn. Its wait cannot reach a client.
            if (work != null) _ = AbandonLate(work);
            call.Dispose();
            return Refuse("service-unavailable");
        }
        catch { call.Dispose(); throw; }
    }

    private async Task AbandonLate(Task<NoticePipeReply> work)
    {
        try { (await work.ConfigureAwait(false)).Abandoned?.Invoke(); }
        catch (OperationCanceledException) { }
        catch (Exception error) { failed?.Invoke(error); }
    }

    private async Task<NoticeMessage> AwaitResult(NoticePipeReply answer, CancellationTokenSource call, string? eventId, Registration route, Registration? dependency)
    {
        var token = call.Token;
        try
        {
            var result = await answer.Result!.WaitAsync(token).ConfigureAwait(false);
            if (route.Retired || dependency?.Retired == true || token.IsCancellationRequested) return Abandon();
            return result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return Abandon();
        }
        catch { answer.Abandoned?.Invoke(); throw; }
        finally { call.Dispose(); }

        NoticeMessage Abandon()
        {
            answer.Abandoned?.Invoke();
            return new NoticeMessage { Type = NoticeTypes.Result, Result = NoticeWaits.Dismissed, EventId = eventId };
        }
    }

    public void Dispose()
    {
        Registration[] registrations;
        lock (_gate) { _disposed = true; registrations = _routes.Values.Distinct().ToArray(); }
        foreach (var registration in registrations) registration.Dispose();
    }
}
