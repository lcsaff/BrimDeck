using System.Text.Json.Nodes;
using BrimDeck.PluginContracts;

namespace BrimDeck.PluginHost;

// Package verification produces a descriptor without running the package's code. Only the
// runtime invokes Create, after checking compatibility and activating required dependencies.
public sealed record PluginDefinition(PluginManifest Manifest, Func<IOfficialPlugin> Create);
public enum PluginStatus { Disabled, Active, Failed, Unavailable, Stopping }
public sealed record PluginInfo(string Id, bool Enabled, PluginStatus Status, string? Error)
{
    public string? Name { get; init; }
    public string? NameEn { get; init; }
}
public sealed record RegisteredContribution(string PluginId, PluginContribution Contribution, Guid Activation = default);

public interface IPluginSettingsStore
{
    JsonNode? Read(string pluginId, string? profileId);
    void Write(string pluginId, string? profileId, JsonNode? value);
}
