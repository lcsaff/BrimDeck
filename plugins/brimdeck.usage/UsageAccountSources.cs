using BrimDeck.Core;

namespace BrimDeck.Usage;

internal sealed class UsageAccountSources : IDesktopSources
{
    public UsageAccountSources(string folder) : this(folder, null) { }
    internal UsageAccountSources(string folder, Action<Task>? track)
    {
        MiMo = new(folder);
        Doubao = new(folder);
        Native = new(MiMo, Doubao, track);
    }
    internal MiMoAccount MiMo { get; }
    internal DoubaoQuotaAccount Doubao { get; }
    public string? ReadMiMoSession() => MiMo.Read();
    public void SaveMiMoSession(string session) => MiMo.Save(session);
    public string? ReadDoubaoQuotaSession(ProviderId id) => Doubao.Read(id);
    public IReadOnlyList<string?[]>? ReadUsageRows(string database, string sql) => UsageStatisticsDatabase.Read(database, sql);
    public IReadOnlyList<string?[]>? QueryDatabase(string database, string sql) => Native.QueryDatabase(database, sql);

    private BrimDeck.Native.DesktopSources Native { get; }
    public string? ReadCursorToken(string database) => Native.ReadCursorToken(database);
    public ClaudeDesktopState ReadClaudeDesktop(DataLocations locations) => Native.ReadClaudeDesktop(locations);
    public GrokBotSignIn ReadGrokBotDesktop(DataLocations locations) => Native.ReadGrokBotDesktop(locations);
    public string? ReadQoderDesktopSignIn(string directory) => Native.ReadQoderDesktopSignIn(directory);
    public string? ReadQwenWorkSignIn(string directory) => Native.ReadQwenWorkSignIn(directory);
    public string? UnprotectUserData(string value) => Native.UnprotectUserData(value);
    public Task<bool> RenewCodeAgentAsync(string home, CancellationToken cancellation) => Native.RenewCodeAgentAsync(home, cancellation);
    public IReadOnlyList<string?[]>? QueryTraeDatabase(string database, string sql) => Native.QueryTraeDatabase(database, sql);
    public bool AntigravityUnreadable => Native.AntigravityUnreadable;

    public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) =>
        Native.FindAntigravityAsync(cancellation);

    public Task<AntigravityCliResult> ReadAntigravityCliResultAsync(CancellationToken cancellation) =>
        AntigravityCli.ReadAsync(cancellation);
}
