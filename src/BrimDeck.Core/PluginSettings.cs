using System.Text.Json;
using System.Text.Json.Nodes;
using NodeValue = System.Text.Json.Nodes.JsonValue;
using System.Text.Json.Serialization.Metadata;

namespace BrimDeck.Core;

// The table describes old flat files only. Plugins read and replace their own opaque object.
public static class PluginSettings
{
    public const int Format = 1;
    public const int InitialPackageFormat = 1;
    private const string PackageFormatKey = "$format";
    internal const string Marker = "SettingsFormat";
    private sealed record Field(string Plugin, string Name, string Legacy, bool Global);
    private static readonly Field[] Fields = DescribeFields().ToArray();

    private static IEnumerable<Field> DescribeFields()
    {
        var groups = new Dictionary<string, string[]>
        {
            ["clock"] = ["NotchClock", "CapsuleClock", "ClockStyle", "ClockColor", "ClockCustomColor", "ClockGradient",
                "Clock24Hour", "ClockSeconds", "ClockDate", "ClockDatePosition", "ClockDateFormat", "ClockWeekday"],
            ["weather"] = ["Weather", "WeatherCities", "WeatherSelected", "WeatherLayout", "NotchWeather", "CapsuleWeather"],
            ["usage"] = ["NotchSummary", "CapsuleSummary", "QuotaRingLetters", "QuotaRingStyle", "QuotaRingRemaining",
                "UsageAutoSync", "QuotaAlerts", "IncludeWsl", "Apps", "RefreshHotkey", "QuickSize"],
            ["music"] = ["NotchMusic", "CapsuleMusic", "NotchEqualizer", "CapsuleEqualizer", "EqualizerAlways", "EqualizerBars",
                "EqualizerColor", "EqualizerCustomColor", "EqualizerMode", "MusicText", "MusicTrackNotice", "MusicTrackNoticeInPart",
                "MusicInstrumentalTitle", "MusicLyricAutoWidth", "MusicTitleAutoWidth", "MusicPausedHide", "MusicCompactCover",
                "MusicPageCover", "MusicIndicatorProgress", "LyricsEnabled", "MusicSimulatedKaraoke", "MusicLyricsLayout",
                "MusicLyricsAlign", "MusicCaptionOrder", "MusicCompactBackdrop", "MusicBackdrop", "MusicDragLeft", "MusicDragRight",
                "MusicDragUp", "MusicDragDown", "MusicSwipeLeft", "MusicSwipeRight", "MusicEqualizerBars", "MusicLyricColor",
                "MusicLyricCustomColor", "NeteaseFullControlEntry", "NeteaseAutoFullControl", "NeteaseFullControl",
                "KugouFullControl", "AppleMusicFullControl", "IgnoredMediaApps"],
            ["monitor"] = ["NotchMonitor", "CapsuleMonitor", "MonitorPalette", "MonitorCustomColors", "CompactWarningColor",
                "CompactCriticalColor", "CompactSmoothing", "CoreDisplay", "CoreMatrixColumns", "ExpandedLayoutGrid",
                "ExpandedCustomCards", "ExpandedCardOrder", "ExpandedReadings", "MonitorInterval", "MonitorTrafficPeriod",
                "MonitorShowFree", "MonitorProcesses", "MonitorSort", "MonitorMain", "MonitorGpu", "MonitorGpuName",
                "MonitorGpuUsage", "MonitorTemperatures", "MonitorStorage", "MonitorPower", "MonitorFrames",
                "CompactMonitor", "CompactMonitorItems", "CompactReadings"],
            ["shelf"] = ["NotchTransfer", "CapsuleTransfer", "ClipboardRecord", "ClipboardClickCopyOnly", "ClipboardExcluded",
                "ClipboardKeepHistory", "ClipboardKeepFor", "TransferDragOut", "TransferRemoveAfterCopyDrop", "ShelfShown",
                "ShelfArrangement", "ShelfSameSideStack", "ShelfFileShare", "ShelfStripWheelSwitch", "ShelfMiddleSwitch",
                "ShelfSwipeSwitch", "ShelfClipView", "ShelfFileView"],
            ["devices"] = ["NotchDevices", "CapsuleDevices", "DeviceChoices", "DeviceFigures", "DeviceLowPercent",
                "DeviceWarningPercent", "DeviceBatteryEstimates", "DeviceConnectNotice", "DeviceBatteryNotice"],
            ["notices"] = ["NotchNotices", "CapsuleNotices", "NoticeIsland", "NoticeWslDistros", "NoticeCommandAccess",
                "NoticeStyles", "NoticeStaySeconds", "NoticeSoundVolume", "NoticeStripIcons", "NoticeHoverStays", "NoticeCodeCopy",
                "NoticeCodes", "NoticeRespectFocus", "NoticesPausedUntil", "NoticeHistory", "NoticeHistoryHours",
                "NoticeHotkey", "NoticeApps", "NoticeAppsListed", "NoticeClockUnlisted"],
            ["agent"] = ["NoticeStripAgents", "NoticeAgentsMerged", "AgentHarnessesFound", "AgentApprovalsHeld",
                "AgentQuestionsHeld", "AgentHarnessesSeen", "AgentStyles", "AgentStyleOf"],
            ["agenda"] = ["AgendaView", "AgendaBlocks", "NotchAgenda", "CapsuleAgenda", "AgendaStripMode", "AgendaStripEvents",
                "AgendaStripTodos", "AgendaStripNote", "AgendaStripEventForm", "AgendaStripTodoForm", "AgendaWeekStart",
                "AgendaEventMinutes", "AgendaRemindTimed", "AgendaRemindAllDay", "AgendaSnoozeMinutes", "AgendaLeftTodos",
                "AgendaDoneTodos", "AgendaFromNotices"],
            ["mail"] = ["MailAccounts"],
            ["sync"] = ["WeTypeClipboardSync", "DoubaoClipboardSync", "LanClipboardSync"]
        };
        Field Map(string plugin, string legacy, string name) => new("brimdeck." + plugin, name, legacy, Profiles.GlobalKeys.Contains(legacy));
        foreach (var (plugin, names) in groups)
            foreach (var name in names) yield return Map(plugin, name, name);
        foreach (var (page, id) in ContributionIds.Pages)
        {
            var plugin = id.Split('.')[1];
            var prefix = page == DeckPage.Usage ? "" : page.ToString();
            yield return Map(plugin, page + "Page", "page.visible");
            yield return Map(plugin, prefix + "Width", "page.width");
            yield return Map(plugin, prefix + "Height", "page.height");
        }
    }

    private static readonly HashSet<string> FlatNames = Fields.Select(field => field.Legacy).ToHashSet(StringComparer.Ordinal);
    internal static bool IsLegacyKey(string key) => FlatNames.Contains(key);

    private static readonly JsonSerializerOptions CanonicalSerializer = CreateSerializer();

    private static JsonSerializerOptions CreateSerializer()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(type =>
        {
            if (type.Type != typeof(DeckSettings)) return;
            for (var index = type.Properties.Count - 1; index >= 0; index--)
                if (FlatNames.Contains(type.Properties[index].Name)) type.Properties.RemoveAt(index);
        });
        return new JsonSerializerOptions { TypeInfoResolver = resolver };
    }

    internal static JsonObject Serialize(DeckSettings settings)
    {
        lock (settings.PluginGlobals)
        lock (settings.PluginValues)
            return JsonSerializer.SerializeToNode(settings, CanonicalSerializer)!.AsObject();
    }

    internal static JsonObject Snapshot(JsonObject scope)
    {
        lock (scope) return (JsonObject)scope.DeepClone();
    }

    private static JsonObject? Scope(DeckSettings settings, Guid? profile, bool create)
    {
        if (profile is null) return settings.PluginGlobals;
        if (profile == settings.CurrentProfile) return settings.PluginValues;
        var stored = Profiles.Find(settings, profile) ?? throw new KeyNotFoundException($"Unknown profile {profile}.");
        if (stored.Values is null && create) stored.Values = new();
        return create ? Object(stored.Values!, nameof(DeckSettings.PluginValues))
            : stored.Values?[nameof(DeckSettings.PluginValues)] as JsonObject;
    }

    public static JsonObject Read(DeckSettings settings, string pluginId, Guid? profileId)
    {
        var scope = Scope(settings, profileId, false);
        if (scope is null) return new();
        lock (scope) return scope[pluginId]?.DeepClone().AsObject() ?? new();
    }

    internal static JsonNode? ReadField(DeckSettings settings, string pluginId, Guid? profileId, string field)
    {
        var scope = Scope(settings, profileId, false);
        if (scope is null) return null;
        lock (scope) return (scope[pluginId] as JsonObject)?[field]?.DeepClone();
    }

    public static void Write(DeckSettings settings, string pluginId, Guid? profileId, JsonObject values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        var scope = Scope(settings, profileId, true)!;
        lock (scope) scope[pluginId] = values.DeepClone();
    }

    public static void Reset(DeckSettings settings, string pluginId)
    {
        settings.PluginGlobals.Remove(pluginId);
        KeepLayout(settings.PluginValues);
        foreach (var profile in settings.Profiles)
            if (profile.Values?[nameof(DeckSettings.PluginValues)] is JsonObject values) KeepLayout(values);

        void KeepLayout(JsonObject scope)
        {
            if (!scope.Remove(pluginId, out var old) || old is not JsonObject bag) return;
            var layout = new JsonObject();
            foreach (var key in new[] { "page.visible", "page.width", "page.height" })
                if (bag.TryGetPropertyValue(key, out var value)) layout[key] = value?.DeepClone();
            if (layout.Count > 0) scope[pluginId] = layout;
        }
    }

    // Only the legacy importer enumerates business fields. A migrated profile is already
    // a map of packages; an old profile or backup is imported before it becomes selectable.
    internal static void ImportRow(JsonObject row, bool isRoot)
    {
        foreach (var field in Fields)
        {
            if (!row.Remove(field.Legacy, out var value) || (field.Global && !isRoot)) continue;
            var scope = Object(row, field.Global ? nameof(DeckSettings.PluginGlobals) : nameof(DeckSettings.PluginValues));
            Object(scope, field.Plugin)[field.Name] = value;
        }
    }

    internal static void Import(JsonObject root)
    {
        foreach (var (row, isRoot) in Rows(root)) ImportRow(row, isRoot);
    }

    private const string ClockPackage = "brimdeck.clock";
    private const string ClockView = "brimdeck.clock.compact";
    private const string NotchVisibility = "notch.visible", CapsuleVisibility = "capsule.visible", CompactVisibility = "compact.visible";

    private static JsonObject? ClockLayout(JsonObject row) =>
        ((row[nameof(DeckSettings.ContributionLayout)] as JsonObject)?["Views"] as JsonObject)?[ClockView] as JsonObject;

    private static JsonObject? ClockValues(JsonObject row) =>
        (row[nameof(DeckSettings.PluginValues)] as JsonObject)?[ClockPackage] as JsonObject;

    private static bool? Boolean(JsonObject? bag, string key) =>
        bag?[key] is NodeValue value && value.TryGetValue<bool>(out var flag) ? flag : null;

    internal static bool HasClockVisibilityOverrides(JsonObject root) => Rows(root).Any(pair =>
        Boolean(ClockLayout(pair.Row), NotchVisibility) is not null || Boolean(ClockLayout(pair.Row), CapsuleVisibility) is not null ||
        Boolean(ClockValues(pair.Row), CompactVisibility) is not null);

    internal static void MigrateClockVisibility(JsonObject root)
    {
        foreach (var (row, _) in Rows(root))
        {
            var layout = ClockLayout(row);
            var clock = ClockValues(row);
            bool? notch = Boolean(layout, NotchVisibility), capsule = Boolean(layout, CapsuleVisibility);
            bool? compact = Boolean(clock, CompactVisibility);
            if (notch is null && capsule is null && compact is null) continue;

            bool showNotch = notch ?? compact ?? Boolean(clock, nameof(DeckSettings.NotchClock)) ?? true;
            bool showCapsule = capsule ?? compact ?? Boolean(clock, nameof(DeckSettings.CapsuleClock)) ?? true;
            clock ??= Object(Object(row, nameof(DeckSettings.PluginValues)), ClockPackage);
            clock[nameof(DeckSettings.NotchClock)] = showNotch;
            clock[nameof(DeckSettings.CapsuleClock)] = showCapsule;
            if (compact is not null) clock.Remove(CompactVisibility);
            if (notch is not null) layout!.Remove(NotchVisibility);
            if (capsule is not null) layout!.Remove(CapsuleVisibility);
        }
    }

    internal static void ExportLegacyProfiles(JsonObject root)
    {
        foreach (var (row, isRoot) in Rows(root))
        {
            if (isRoot || row[nameof(DeckSettings.PluginValues)] is not JsonObject scope) continue;
            foreach (var field in Fields)
                if (!field.Global && !row.ContainsKey(field.Legacy) && scope[field.Plugin] is JsonObject bag && bag.TryGetPropertyValue(field.Name, out var value))
                    row[field.Legacy] = value?.DeepClone();
            ContributionIds.Unpack(row);
        }
    }

    internal static void Pack(JsonObject root)
    {
        root[Marker] = Format;
        foreach (var (row, isRoot) in Rows(root))
        {
            ContributionIds.Pack(row);
            foreach (var scopeName in new[] { nameof(DeckSettings.PluginGlobals), nameof(DeckSettings.PluginValues) })
                if (row[scopeName] is JsonObject scope)
                    foreach (var bag in scope.Select(pair => pair.Value).OfType<JsonObject>())
                        if (!bag.ContainsKey(PackageFormatKey)) bag[PackageFormatKey] = InitialPackageFormat;
        }
    }

    internal static bool ReadFormat(JsonObject root)
    {
        if (!root.Remove(Marker, out var marker)) return false;
        if (marker is not NodeValue value || !value.TryGetValue<int>(out var format) || format != Format)
            throw new UnsupportedSettingsFormatException();
        foreach (var (row, _) in Rows(root)) ContributionIds.Unpack(row);
        return true;
    }

    private static IEnumerable<(JsonObject Row, bool Root)> Rows(JsonObject root)
    {
        yield return (root, true);
        if (root[nameof(DeckSettings.Profiles)] is not JsonArray profiles) yield break;
        foreach (var profile in profiles.OfType<JsonObject>())
            if (profile[nameof(DeckProfile.Values)] is JsonObject values) yield return (values, false);
    }

    internal static JsonObject Object(JsonObject parent, string name)
    {
        if (parent[name] is JsonObject obj) return obj;
        var created = new JsonObject();
        parent[name] = created;
        return created;
    }
}

internal sealed class UnsupportedSettingsFormatException() : IOException(Loc.T("此配置格式需要更新版本的 BrimDeck。", "This settings format needs a newer version of BrimDeck."));
