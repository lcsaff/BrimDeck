using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BrimDeck.Core;

public sealed partial class DeckSettings
{
    // Compatibility accessors point into the installed or absent package's own JSON object.
    private PackageOptions AgendaGlobalOptions => new(PluginGlobals, "brimdeck.agenda");
    private PackageOptions AgendaProfileOptions => new(PluginValues, "brimdeck.agenda");
    private PackageOptions AgentGlobalOptions => new(PluginGlobals, "brimdeck.agent");
    private PackageOptions ClockProfileOptions => new(PluginValues, "brimdeck.clock");
    private PackageOptions DevicesGlobalOptions => new(PluginGlobals, "brimdeck.devices");
    private PackageOptions DevicesProfileOptions => new(PluginValues, "brimdeck.devices");
    private PackageOptions MailGlobalOptions => new(PluginGlobals, "brimdeck.mail");
    private PackageOptions MonitorGlobalOptions => new(PluginGlobals, "brimdeck.monitor");
    private PackageOptions MonitorProfileOptions => new(PluginValues, "brimdeck.monitor");
    private PackageOptions MusicGlobalOptions => new(PluginGlobals, "brimdeck.music");
    private PackageOptions MusicProfileOptions => new(PluginValues, "brimdeck.music");
    private PackageOptions NoticesGlobalOptions => new(PluginGlobals, "brimdeck.notices");
    private PackageOptions NoticesProfileOptions => new(PluginValues, "brimdeck.notices");
    private PackageOptions ShelfGlobalOptions => new(PluginGlobals, "brimdeck.shelf");
    private PackageOptions ShelfProfileOptions => new(PluginValues, "brimdeck.shelf");
    private PackageOptions SyncProfileOptions => new(PluginValues, "brimdeck.sync");
    private PackageOptions UsageGlobalOptions => new(PluginGlobals, "brimdeck.usage");
    private PackageOptions UsageProfileOptions => new(PluginValues, "brimdeck.usage");
    private PackageOptions WeatherGlobalOptions => new(PluginGlobals, "brimdeck.weather");
    private PackageOptions WeatherProfileOptions => new(PluginValues, "brimdeck.weather");

    private readonly struct PackageOptions(JsonObject scope, string id)
    {
        // Older typed consumers can use defaults for a schema they do not understand.
        // They must never write those defaults back into the newer package data.
        private static readonly ConditionalWeakTable<JsonObject, JsonObject> OlderViews = new();
        private JsonObject Bag()
        {
            var bag = PluginSettings.Object(scope, id);
            return bag["$format"] is System.Text.Json.Nodes.JsonValue version &&
                (!version.TryGetValue<int>(out var format) || format > PluginSettings.InitialPackageFormat)
                ? OlderViews.GetValue(bag, static _ => new JsonObject()) : bag;
        }

        public T Get<T>(string key, Func<T> initial, Func<T, T>? validate = null)
        {
            lock (scope)
            {
                var bag = scope.ContainsKey(id) ? Bag() : null;
                if (bag is not null && bag.TryGetPropertyValue(key, out var node))
                {
                    if (node is null) return default!;
                    if (node is System.Text.Json.Nodes.JsonValue scalar && scalar.TryGetValue<T>(out var value))
                        return validate is null ? value : validate(value);
                    var decoded = node.Deserialize<T>()!;
                    if (validate != null) decoded = validate(decoded);
                    // Keep the instance for callers that edit collections in place. DeepClone
                    // takes an ordinary, detached JSON snapshot of the current typed value.
                    bag[key] = System.Text.Json.Nodes.JsonValue.Create(decoded);
                    return decoded!;
                }
                var created = initial();
                if (created is not null && !typeof(T).IsValueType && typeof(T) != typeof(string))
                    (bag ?? Bag())[key] = System.Text.Json.Nodes.JsonValue.Create(created);
                return created;
            }
        }

        public void Set<T>(string key, T value)
        {
            lock (scope) Bag()[key] = System.Text.Json.Nodes.JsonValue.Create(value);
        }
    }
}
