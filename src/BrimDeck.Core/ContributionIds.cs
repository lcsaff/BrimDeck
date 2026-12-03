using System.Text.Json.Nodes;
using NodeValue = System.Text.Json.Nodes.JsonValue;

namespace BrimDeck.Core;

// Stable IDs and their projection to settings written by releases that used enums.
public static class ContributionIds
{
    public static IReadOnlyDictionary<DeckPage, string> Pages { get; } = new Dictionary<DeckPage, string>
    {
        [DeckPage.Usage] = "brimdeck.usage.page", [DeckPage.Music] = "brimdeck.music.page",
        [DeckPage.Monitor] = "brimdeck.monitor.page", [DeckPage.Clipboard] = "brimdeck.shelf.page",
        [DeckPage.Devices] = "brimdeck.devices.page", [DeckPage.Weather] = "brimdeck.weather.page",
        [DeckPage.Notices] = "brimdeck.notices.page", [DeckPage.Agenda] = "brimdeck.agenda.page"
    };
    public static IReadOnlyDictionary<CompactPart, string> Parts { get; } = new Dictionary<CompactPart, string>
    {
        [CompactPart.Rings] = "brimdeck.usage.compact", [CompactPart.Music] = "brimdeck.music.compact",
        [CompactPart.Equalizer] = "brimdeck.music.equalizer", [CompactPart.Monitor] = "brimdeck.monitor.compact",
        [CompactPart.Transfer] = "brimdeck.shelf.compact", [CompactPart.Devices] = "brimdeck.devices.compact",
        [CompactPart.Weather] = "brimdeck.weather.compact", [CompactPart.Clock] = "brimdeck.clock.compact",
        [CompactPart.Notices] = "brimdeck.notices.compact", [CompactPart.Agents] = "brimdeck.agent.compact",
        [CompactPart.Agenda] = "brimdeck.agenda.compact"
    };
    private static readonly Dictionary<int, string> PageIds = Pages.ToDictionary(p => (int)p.Key, p => p.Value);
    private static readonly Dictionary<int, string> PartIds = Parts.ToDictionary(p => (int)p.Key, p => p.Value);
    private static readonly Dictionary<int, string> OpeningIds = Enum.GetValues<DefaultDeckPage>().ToDictionary(
        value => (int)value, value => DeckPages.Opening(value) is { } page ? Pages[page] : value == DefaultDeckPage.Last ? "last" : "hover");

    // Materialize the layout of a legacy profile once; unknown contribution IDs stay untouched.
    internal static void ImportLayout(DeckSettings settings)
    {
        var layout = settings.ContributionLayout;
        layout[nameof(settings.PageOrder)] ??= List(settings.PageOrder.Select(page => Pages[page]));
        layout[nameof(settings.CapsuleOrder)] ??= List(settings.CapsuleOrder.Select(part => Parts[part]));
        layout[nameof(settings.NotchOrder)] ??= List(settings.NotchOrder.Select(part => Parts[part]));
        layout[nameof(settings.DefaultPage)] ??= OpeningIds.GetValueOrDefault((int)settings.DefaultPage, "last");
        layout[nameof(settings.LastPage)] ??= PageIds.GetValueOrDefault((int)settings.LastPage);

        static JsonArray List(IEnumerable<string> ids) =>
            new(ids.Select(id => (JsonNode?)NodeValue.Create(id)).ToArray());
    }

    // Keep the legacy projection readable in old backups and older host versions.
    internal static void SyncLegacyChoice(DeckSettings settings, string key, string id)
    {
        if (key == nameof(settings.DefaultPage))
            settings.DefaultPage = (DefaultDeckPage)OpeningIds.FirstOrDefault(pair => pair.Value == id, new((int)DefaultDeckPage.Last, "")).Key;
        else if (key == nameof(settings.LastPage) && Pages.FirstOrDefault(pair => pair.Value == id) is { Value: not null } page)
            settings.LastPage = page.Key;
    }

    internal static void SyncLegacyOrder(DeckSettings settings, string key, IEnumerable<string> ids)
    {
        if (key == nameof(settings.PageOrder))
            settings.PageOrder = ids.Join(Pages, id => id, pair => pair.Value, (_, pair) => pair.Key).ToList();
        else
            settings.SetCompactOrder(key == nameof(settings.NotchOrder) ? CompactStyle.Notch : CompactStyle.Capsule,
                ids.Join(Parts, id => id, pair => pair.Value, (_, pair) => pair.Key));
    }

    internal static void Pack(JsonObject row)
    {
        var layout = PluginSettings.Object(row, nameof(DeckSettings.ContributionLayout));
        PackOrder(nameof(DeckSettings.PageOrder), PageIds);
        PackOrder(nameof(DeckSettings.NotchOrder), PartIds);
        PackOrder(nameof(DeckSettings.CapsuleOrder), PartIds);
        PackChoice(nameof(DeckSettings.DefaultPage), OpeningIds, (int)DefaultDeckPage.Last);
        PackChoice(nameof(DeckSettings.LastPage), PageIds, (int)DeckPage.Usage);

        void PackOrder(string key, Dictionary<int, string> ids)
        {
            if (!row.Remove(key, out var raw) || raw is not JsonArray old) return;
            var current = new Queue<string>(old.Select(node => (int?)node).OfType<int>()
                .Where(ids.ContainsKey).Select(value => ids[value]).Distinct());
            var kept = new List<string>();
            // A temporarily absent or new contribution keeps its slot when the old settings UI reorders known entries.
            if (layout[key] is JsonArray previous)
                foreach (var node in previous)
                    if (node is NodeValue value && value.TryGetValue<string>(out var id))
                    {
                        if (!ids.ContainsValue(id)) kept.Add(id);
                        else if (current.TryDequeue(out var next)) kept.Add(next);
                    }
            kept.AddRange(current);
            layout[key] = new JsonArray(kept.Distinct().Select(id => (JsonNode?)id).ToArray());
        }
        void PackChoice(string key, Dictionary<int, string> ids, int fallback)
        {
            if (!row.Remove(key, out var raw) || (int?)raw is not { } value || !ids.TryGetValue(value, out var id)) return;
            // An unrecognized saved choice remains available to the registered-page navigation.
            if (value == fallback && layout[key] is NodeValue saved && saved.TryGetValue<string>(out var previous) && !ids.ContainsValue(previous)) return;
            layout[key] = id;
        }
    }

    internal static void Unpack(JsonObject row)
    {
        if (row[nameof(DeckSettings.ContributionLayout)] is not JsonObject layout) return;
        UnpackOrder(nameof(DeckSettings.PageOrder), PageIds);
        UnpackOrder(nameof(DeckSettings.NotchOrder), PartIds);
        UnpackOrder(nameof(DeckSettings.CapsuleOrder), PartIds);
        UnpackChoice(nameof(DeckSettings.DefaultPage), OpeningIds);
        UnpackChoice(nameof(DeckSettings.LastPage), PageIds);

        void UnpackOrder(string key, Dictionary<int, string> ids)
        {
            if (layout[key] is not JsonArray order) return;
            var values = new JsonArray();
            foreach (var node in order)
                if (node is NodeValue value && value.TryGetValue<string>(out var id))
                    foreach (var (number, name) in ids)
                        if (name == id) { values.Add(number); break; }
            row[key] = values;
        }
        void UnpackChoice(string key, Dictionary<int, string> ids)
        {
            if (layout[key] is not NodeValue value || !value.TryGetValue<string>(out var id)) return;
            foreach (var (number, name) in ids)
                if (name == id) { row[key] = number; break; }
        }
    }
}
