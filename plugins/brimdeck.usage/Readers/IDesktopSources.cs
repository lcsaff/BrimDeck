namespace BrimDeck.Core;

public sealed record LocalEndpoint(int Port, string Scheme, string Token);
public interface IDesktopSources
{
    ClaudeDesktopState ReadClaudeDesktop(DataLocations locations) => new(false, []);
    GrokBotSignIn ReadGrokBotDesktop(DataLocations locations) => new(false, "");
    string? ReadCursorToken(string database);
    Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation);
    Task<string?> ReadAntigravityCliAsync(CancellationToken cancellation) => Task.FromResult<string?>(null);
    async Task<AntigravityCliResult> ReadAntigravityCliResultAsync(CancellationToken cancellation)
    {
        var report = await ReadAntigravityCliAsync(cancellation).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(report) ? new(AntigravityCliStatus.Failed) : new(AntigravityCliStatus.Ok, report);
    }
    // Whether the last FindAntigravityAsync found Antigravity's language server without endpoints because its command line
    // could not be read (Antigravity runs as administrator) and it wrote no service file.
    bool AntigravityUnreadable => false;
    // Runs a read-only query against a local SQLite database; null means the database could not be opened or queried.
    IReadOnlyList<string?[]>? QueryDatabase(string database, string sql) => null;
    // Runs one of the bundled readers' queries for local model and usage statistics.
    IReadOnlyList<string?[]>? ReadUsageRows(string database, string sql) => QueryDatabase(database, sql);
    // Decrypts the base64 of a Windows DPAPI blob of the current user (CodeAgent's sign-in); null when it cannot.
    string? UnprotectUserData(string base64) => null;
    // Runs CodeAgent CLI's `auth status` to renew an expired CodeAgent sign-in kept in home (CodeAgentUsage); true when the file
    // then holds a later expiry than before.
    Task<bool> RenewCodeAgentAsync(string home, CancellationToken cancellation) => Task.FromResult(false);
    // The Xiaomi account signed in to in BrimDeck for Xiaomi MiMo (MiMoUsage.MiMoSession, serialized); null when none is.
    string? ReadMiMoSession() => null;
    // Replaces it with a renewed one.
    void SaveMiMoSession(string session) { }
    // The sign-in the Qoder desktop app keeps in its data folder (auth.v1.dat, encrypted with the app's os_crypt key), decrypted;
    // null when there is none or it cannot be decrypted.
    string? ReadQoderDesktopSignIn(string folder) => null;
    // The sign-in a QwenWork desktop app (either edition) keeps in its data folder (QwenWorkUsage.SignInFile, encrypted the same way), decrypted;
    // null when there is none or it cannot be decrypted.
    string? ReadQwenWorkSignIn(string folder) => null;
    // Runs a read-only query against an encrypted local Trae database (TraeUsage.DecryptDatabase) in memory without writing plaintext to disk;
    // null when the database cannot be decrypted or queried.
    IReadOnlyList<string?[]>? QueryTraeDatabase(string database, string sql) => null;
    // The Doubao (ProviderId.Doubao) or Dola (ProviderId.Dola) browser sign-in kept in BrimDeck (DoubaoQuotaUsage.Session, serialized);
    // null when none is signed in.
    string? ReadDoubaoQuotaSession(ProviderId id) => null;
}
