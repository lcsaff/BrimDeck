using System.Text.Json.Nodes;

namespace BrimDeck.PluginContracts;

public sealed record PluginDependency(string Id, string MinVersion, string? MaxVersion = null);
public sealed record PluginManifest(string Id, string Version, string MinHostVersion, string MaxHostVersion,
    string EntryAssembly, string EntryType, string[] ContributionIds, PluginDependency[] Dependencies)
{
    public string? Name { get; init; }
    public string? NameEn { get; init; }
    public Dictionary<string, string>? SettingsAliases { get; init; }
    public string[]? DataPaths { get; init; }
    public PluginBackupFiles[]? BackupFiles { get; init; }
    public PluginBackupCollection[]? BackupCollections { get; init; }
    public Guid[]? CredentialIds { get; init; }
    public PluginCredentialCollection? CredentialCollection { get; init; }
}

public sealed record PluginBackupFiles(string ArchiveFolder, string DataFolder, string Field, string Prefix,
    string[] Groups, string[] Extensions, long MaxFileBytes);

public sealed record PluginBackupCollection(string Entry, string DataFile, string Key);

public interface IPluginBackupCollections
{
    JsonArray ExportRows(string entry);
    // Imports replace existing rows with the same key. A retry of the same rows is idempotent.
    void ImportRows(string entry, JsonArray rows);
}

public sealed record PluginCredentialCollection(string Collection, string Key, string? Provider = null, string? ExportWhen = null);

public enum ContributionKind { Page, Compact, Prompt, Settings, Command, Hotkey, Background, Theme, TrayCommand, Indicator }
public sealed record PluginContribution(string Id, ContributionKind Kind, string Title, string? TitleEn = null, JsonNode? State = null)
{
    // For a Hotkey, an optional global key combination in the host's regular settings syntax.
    public string? Gesture { get; init; }
    public string? GestureSetting { get; init; }
}
public sealed record PluginView(string ContributionId, string WindowId, string? ProfileId, bool Visible);
public sealed record PluginCommandResult(bool Success, string? Error = null, JsonNode? Value = null);

// One instance per activation. An instance implementing IDisposable releases its own resources
// after cancellation. Own also tracks resources acquired before activation succeeds.
public interface IOfficialPlugin
{
    void Activate(IPluginContext context);
}

public interface IPluginContext
{
    string PluginId { get; }
    CancellationToken Lifetime { get; }
    void Register(PluginContribution contribution);
    void Own(IDisposable resource);
    // Work that must finish before activation resources can be disposed.
    void Track(Task work) { }
    void Publish(string contributionId, JsonNode? state);
    // An independent copy from this activation's verified package. Paths are relative to the package root.
    // Caller owns the read-only lease. It keeps an external helper file stable while another process reads it.
    FileStream? OpenExternalFile(string relativePath) => null;
    byte[] ReadResource(string relativePath);
    // A null profile is the plugin's global scope. Values are JSON snapshots.
    JsonNode? ReadSettings(string? profileId);
    void WriteSettings(string? profileId, JsonNode? value);
}

public interface IPluginViews
{
    void VisibilityChanged(PluginView view);
}

public interface IPluginCommands
{
    ValueTask<PluginCommandResult> ExecuteAsync(string contributionId, JsonNode? arguments, CancellationToken cancellation);
}
