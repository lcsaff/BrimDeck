namespace BrimDeck.Core;

public sealed record ProviderTestResult(ProviderSnapshot Snapshot, double Seconds, IReadOnlyList<string> Logs);

// The legacy settings and details views keep their operations while the official usage package owns the reader.
public interface IUsageReader : IDisposable
{
    event Action<bool>? BackgroundReadFinished;
    Task<List<ProviderSnapshot>> RefreshAsync(DeckSettings settings, CancellationToken cancellation = default,
        DateTime? usageStart = null, Action<IReadOnlyList<ProviderSnapshot>>? progress = null, bool backgroundCompletion = false);
    void RestoreLastReadings(IEnumerable<ProviderSnapshot> restored);
    Task<ProviderTestResult> TestProviderAsync(AppEntry entry, CancellationToken ct = default);
    bool WorkBuddyConnected(ProviderId id);
    Task<bool> ConnectWorkBuddyAsync(ProviderId id, Func<string, bool> open, CancellationToken ct);
    void DisconnectWorkBuddy(ProviderId id);
    bool VolcengineConnected(ProviderId id);
    Task<bool> ConnectVolcengineAsync(ProviderId id, Func<string, bool> open, Action<string> showCode, CancellationToken ct);
    void DisconnectVolcengine(ProviderId id);
    bool QianwenConnected(ProviderId id);
    Task<bool> ConnectQianwenAsync(ProviderId id, Func<string, bool> open, CancellationToken ct);
    void DisconnectQianwen(ProviderId id);
}
