using System.Collections;
using BrimDeck.Core;
using BrimDeck.PluginContracts;

namespace BrimDeck;

public partial class App
{
    private sealed class PackageCredentials(App app, IPluginContext context) : IProviderSecrets
    {
        private PluginManifest? Manifest => app.OfficialCatalog.GetValueOrDefault(context.PluginId)?.Plugin;
        internal static IEnumerable<(Guid Id, object? Provider, bool Exportable)> Entries(PluginManifest? manifest, DeckSettings settings)
        {
            if (manifest?.CredentialCollection is not { } spec) yield break;
            var collection = typeof(DeckSettings).GetProperty(spec.Collection) ??
                throw new InvalidOperationException($"Unknown credential collection {spec.Collection}.");
            if (collection.GetValue(settings) is not IEnumerable rows) yield break;
            var rowType = collection.PropertyType.GetGenericArguments().Single();
            var key = rowType.GetProperty(spec.Key) ?? throw new InvalidOperationException($"Unknown credential key {spec.Key}.");
            var provider = spec.Provider is null ? null : rowType.GetProperty(spec.Provider) ??
                throw new InvalidOperationException($"Unknown credential provider {spec.Provider}.");
            var export = spec.ExportWhen is null ? null : rowType.GetProperty(spec.ExportWhen) ??
                throw new InvalidOperationException($"Unknown export marker {spec.ExportWhen}.");
            foreach (var row in rows)
                if (key.GetValue(row) is Guid id && id != Guid.Empty) yield return (id, provider?.GetValue(row), export?.GetValue(row) is Guid revision && revision != Guid.Empty);
        }

        internal static IEnumerable<Guid> Keys(PluginManifest? manifest, DeckSettings settings) =>
            (manifest?.CredentialIds ?? []).Concat(Entries(manifest, settings).Select(entry => entry.Id));

        private bool Owns(Guid id) => id != Guid.Empty && !context.Lifetime.IsCancellationRequested &&
            Keys(Manifest, app.Settings).Contains(id) && !ClaimedElsewhere(id);

        private bool ClaimedElsewhere(Guid id) => app.OfficialCatalog.Values.Any(package =>
            package.Plugin?.Id != context.PluginId && Keys(package.Plugin, app.Settings).Contains(id));

        public string Read(Guid id) => Owns(id) ? app.Secrets.Read(id) : "";
        public void Delete(Guid id) { if (Owns(id)) app.Secrets.Delete(id); }
        public void Write(Guid id, string secret)
        {
            if (Owns(id)) { app.Secrets.Write(id, secret); return; }
            // A newly connected account saves its first secret before committing its settings row.
            if (id != Guid.Empty && !context.Lifetime.IsCancellationRequested && Manifest?.CredentialCollection is not null &&
                !ClaimedElsewhere(id) && app.Secrets.Read(id).Length == 0) app.Secrets.Write(id, secret);
        }
    }

    private void ReconcileCredentials(DeckSettings before, DeckSettings after)
    {
        foreach (var package in OfficialCatalog.Values)
        {
            var current = PackageCredentials.Entries(package.Plugin, after).ToDictionary(entry => entry.Id);
            foreach (var old in PackageCredentials.Entries(package.Plugin, before))
                if ((package.Plugin?.CredentialCollection?.ExportWhen is null || old.Exportable) &&
                    (!current.TryGetValue(old.Id, out var replacement) || !Equals(old.Provider, replacement.Provider)))
                {
                    if (!OfficialCatalog.Values.Any(other => other != package && PackageCredentials.Keys(other.Plugin, after).Contains(old.Id)))
                        Secrets.Delete(old.Id);
                }
        }
    }
}
