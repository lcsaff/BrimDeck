using System.IO;
using System.Security.Cryptography;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;

namespace BrimDeck.Agent;

internal sealed class AgentHistoryStore(string dataDirectory)
{
    private sealed class Protection(byte[] entropy) : INoticeProtector
    {
        public byte[] Protect(byte[] data) => ProtectedData.Protect(data, entropy, DataProtectionScope.CurrentUser);
        public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, entropy, DataProtectionScope.CurrentUser);
    }

    private readonly NoticeHistory _history = new(Path.Combine(dataDirectory, "agents"), new Protection("BrimDeck.Agents.v1"u8.ToArray()));
    private bool? _enabled;
    private string MigrationMarker => Path.Combine(_history.DirectoryPath, "history-migrated");

    private void MarkMigrated()
    {
        if (File.Exists(MigrationMarker)) return;
        try { using var marker = new FileStream(MigrationMarker, FileMode.CreateNew, FileAccess.Write, FileShare.Read); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public void Configure(bool enabled, Action<IEnumerable<AgentSession>> restore)
    {
        if (_enabled == enabled) return;
        if (NoticeStorage.Prepare(_history.DirectoryPath, create: true) != NoticeStorage.FolderTrust.Trusted) return;
        if (!enabled)
        {
            _enabled = false;
            MarkMigrated();
            _history.Delete();
            return;
        }

        var state = _history.Load(out _, out _, out var sessions);
        if (state is not (NoticeHistoryState.Loaded or NoticeHistoryState.Empty)) return;
        if (state == NoticeHistoryState.Empty && !File.Exists(MigrationMarker))
        {
            var legacy = new NoticeHistory(Path.Combine(dataDirectory, "notices"), new Protection("BrimDeck.Notices.v1"u8.ToArray()));
            if (NoticeStorage.Prepare(legacy.DirectoryPath, create: false) == NoticeStorage.FolderTrust.Trusted
                && legacy.Load(out _, out _, out var previous) == NoticeHistoryState.Loaded) sessions = previous;
        }
        _enabled = true;
        restore(sessions);
    }

    public bool Save(IReadOnlyList<AgentSession> sessions)
    {
        if (_enabled != true || NoticeStorage.Check(_history.DirectoryPath, unknown: false) != NoticeStorage.FolderTrust.Trusted) return false;
        try
        {
            if (!_history.Save([], [], agents: sessions)) return false;
            MarkMigrated();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException) { return false; }
    }
}
