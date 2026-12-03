using BrimDeck.Core.Notices;
using BrimDeck.Core.Agenda;

namespace BrimDeck.Core;

public sealed partial class DeckSettings
{
    // Flat settings and their public compatibility API predate the package lifecycle.
    // A host store replaces this callback with the validators of its active packages.
    internal Action<DeckSettings>? PackageValidation { get; set; } = NormalizeLegacyPackages;

    internal void UsePackageFormat()
    {
        if (PackageValidation == NormalizeLegacyPackages) PackageValidation = null;
    }

    private static void NormalizeLegacyPackages(DeckSettings settings) => NormalizeLegacyPackages(settings, presentOnly: false);

    internal static void NormalizeImportedPackages(DeckSettings settings) => NormalizeLegacyPackages(settings, presentOnly: true);

    private static void NormalizeLegacyPackages(DeckSettings settings, bool presentOnly)
    {
        bool Contains(string id) => !presentOnly || settings.PluginGlobals.ContainsKey(id) || settings.PluginValues.ContainsKey(id);
        if (Contains("brimdeck.agent")) settings.NormalizeAgentOptions();
        if (Contains("brimdeck.mail")) settings.NormalizeMailOptions();
        if (Contains("brimdeck.usage")) settings.NormalizeUsageOptions();
        if (Contains("brimdeck.music")) settings.NormalizeMusicOptions();
        if (Contains("brimdeck.monitor")) settings.NormalizeMonitorOptions();
        if (Contains("brimdeck.devices")) settings.NormalizeDevicesOptions();
        if (Contains("brimdeck.agenda")) settings.NormalizeAgendaOptions();
        if (Contains("brimdeck.shelf")) settings.NormalizeShelfOptions();
        if (Contains("brimdeck.weather")) settings.NormalizeWeatherOptions();
        if (Contains("brimdeck.clock")) settings.NormalizeClockOptions();
        if (Contains("brimdeck.notices")) settings.NormalizeNoticesOptions();
    }

    private void NormalizeAgentOptions()
    {
        AgentHarnessesFound = [.. (AgentHarnessesFound ?? []).Where(id => id is { Length: > 0 }).Distinct(StringComparer.Ordinal)];
        AgentApprovalsHeld = [.. (AgentApprovalsHeld ?? []).Where(id => id is { Length: > 0 }).Distinct(StringComparer.Ordinal)];
        AgentQuestionsHeld = [.. (AgentQuestionsHeld ?? []).Where(id => id is { Length: > 0 }).Distinct(StringComparer.Ordinal)];
        AgentHarnessesSeen = [.. (AgentHarnessesSeen ?? []).Where(id => id is { Length: > 0 }).Distinct(StringComparer.Ordinal)];
        AgentStyles = BrimDeck.Core.Agents.AgentStyle.Normalize(AgentStyles);
        // A tool keeps its choice only while that style exists and is not the default, which needs no entry.
        AgentStyleOf = (AgentStyleOf ?? []).Where(pair => pair.Key is { Length: > 0 } && pair.Value != BrimDeck.Core.Agents.AgentStyle.DefaultId && AgentStyles.Any(style => style.Id == pair.Value))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    }

    private void NormalizeMailOptions()
    {
        MailAccounts = [.. (MailAccounts ?? []).OfType<BrimDeck.Core.Mail.MailAccount>()];
    }

    private void NormalizeUsageOptions()
    {
        var seen = new HashSet<Guid>();
        Apps = Apps.Where(app => app is not null && LegacyUsageSchema.IsQuotaSource(app.QuotaSource)).ToList();
        int shown = 0;
        foreach (var app in Apps)
        {
            // Rows switched on past the limit are kept with their settings but switched off.
            if (app.Enabled && ++shown > AppPresets.MaximumShownApps) app.Enabled = false;
            if (app.InstanceId == Guid.Empty || !seen.Add(app.InstanceId))
            {
                do { app.InstanceId = Guid.NewGuid(); } while (!seen.Add(app.InstanceId));
            }
            app.Normalize();
        }
        Width = double.IsFinite(Width) ? Math.Clamp(Width, DeckPages.MinWidth, DeckPages.MaxWidth) : 760;
        Width = Math.Max(Width, MinimumWidth);
        Height = double.IsFinite(Height) ? Math.Clamp(Height, DeckPages.MinHeight, DeckPages.MaxHeight) : 240;
        if (QuickSize is { } quick && !Enum.IsDefined(quick)) QuickSize = null;
        SetHotkey(HotkeyKind.Refresh, RefreshHotkey);
    }

    private void NormalizeMusicOptions()
    {
        MusicWidth = double.IsFinite(MusicWidth) ? Math.Clamp(MusicWidth, DeckPages.MinWidth, DeckPages.MaxWidth) : 440;
        MusicHeight = double.IsFinite(MusicHeight) ? Math.Clamp(MusicHeight, DeckPages.MinHeight, DeckPages.MaxHeight) : 200;
        if (!Enum.IsDefined(MusicText)) MusicText = CompactMusicText.None;
        if (!Enum.IsDefined(MusicLyricsLayout)) MusicLyricsLayout = MusicLyricsLayout.Columns;
        if (!Enum.IsDefined(MusicLyricsAlign)) MusicLyricsAlign = MusicLyricsAlign.Left;
        if (!Enum.IsDefined(MusicCaptionOrder)) MusicCaptionOrder = MusicCaptionOrder.TitleArtist;
        if (!Enum.IsDefined(MusicCompactBackdrop)) MusicCompactBackdrop = MusicBackdrop.None;
        if (!Enum.IsDefined(MusicBackdrop)) MusicBackdrop = MusicBackdrop.None;
        IgnoredMediaApps = (IgnoredMediaApps ?? []).OfType<IgnoredMediaApp>().Where(app => !string.IsNullOrWhiteSpace(app.AppId))
            .Select(app => new IgnoredMediaApp(app.AppId.Trim(), (app.Name ?? "").Trim(), (app.Path ?? "").Trim()))
            .DistinctBy(app => app.AppId, StringComparer.OrdinalIgnoreCase).Take(AppPresets.MaximumIgnoredMediaApps).ToList();
        EqualizerMode = EqualizerMode;
        EqualizerBars = EqualizerBars;
        MusicEqualizerBars = MusicEqualizerBars;
        MusicPausedHide = MusicPausedHide;
    }

    private void NormalizeMonitorOptions()
    {
        MonitorWidth = double.IsFinite(MonitorWidth) ? Math.Clamp(MonitorWidth, DeckPages.MinWidth, DeckPages.MaxWidth) : MonitorSizes.Default.Width;
        MonitorHeight = double.IsFinite(MonitorHeight) ? Math.Clamp(MonitorHeight, DeckPages.MinHeight, DeckPages.MaxHeight) : MonitorSizes.Default.Height;
        if (!Enum.IsDefined(MonitorPalette)) MonitorPalette = MonitorPalette.Theme;
        MonitorCustomColors ??= new();
        MonitorCustomColors.Normalize();
        CompactWarningColor = AppPresets.NormalizeColor(CompactWarningColor) is { Length: > 0 } warning ? warning : null;
        CompactCriticalColor = AppPresets.NormalizeColor(CompactCriticalColor) is { Length: > 0 } critical ? critical : null;
        MonitorInterval = Math.Clamp(MonitorInterval, 1, 2);
        if (!Enum.IsDefined(MonitorTrafficPeriod)) MonitorTrafficPeriod = TrafficPeriod.Today;
        if (!Enum.IsDefined(MonitorSort)) MonitorSort = ProcessSort.Cpu;
        if (!Enum.IsDefined(MonitorMain)) MonitorMain = MonitorMain.Cpu;
        if (!Enum.IsDefined(MonitorGpuUsage)) MonitorGpuUsage = GpuUsageSource.Driver;
        MonitorGpu = string.IsNullOrWhiteSpace(MonitorGpu) ? null : MonitorGpu.Trim();
        MonitorGpuName = MonitorGpu is null || string.IsNullOrWhiteSpace(MonitorGpuName) ? null : MonitorGpuName.Trim();
        if (!Enum.IsDefined(CompactSmoothing)) CompactSmoothing = CompactSmoothing.Ten;
        if (!Enum.IsDefined(CoreDisplay)) CoreDisplay = CoreDisplay.Auto;
        CoreMatrixColumns = CoreDisplayOptions.NormalizeColumns(CoreMatrixColumns);
        if (ExpandedGridTiles is not null) ExpandedGridTiles = MonitorGridOptions.Normalize(ExpandedGridTiles);
        ExpandedCardOrder = MonitorCardOptions.Normalize(ExpandedCardOrder);
        if (!Enum.IsDefined(CompactMonitor)) CompactMonitor = CompactMonitorMode.Full;
        CompactMonitorItems &= CompactMonitorItems.All;
        if (CompactMonitorItems == CompactMonitorItems.None) CompactMonitorItems = CompactMonitorItems.Cpu;
        if (ExpandedTable is { } expanded)
        {
            ExpandedTable = MonitorReadingOptions.Normalize(expanded);
            (MonitorProcesses, MonitorStorage, MonitorPower, MonitorFrames) = MonitorReadingOptions.Switches(ExpandedTable);
        }
        CompactReadings = Core.CompactReadingOptions.Normalize(CompactReadings);
        Core.CompactReadingOptions.MoveColors(this);
        CompactMonitor = Core.CompactReadingOptions.Preset(CompactReadings) ?? CompactMonitorMode.Custom;
        CompactMonitorItems = Core.CompactReadingOptions.Shown(CompactReadings);
    }

    private void NormalizeDevicesOptions()
    {
        DevicesWidth = double.IsFinite(DevicesWidth) ? Math.Clamp(DevicesWidth, DeckPages.MinWidth, DeckPages.MaxWidth) : 460;
        DevicesHeight = double.IsFinite(DevicesHeight) ? Math.Clamp(DevicesHeight, DeckPages.MinHeight, DeckPages.MaxHeight) : 200;
        DeviceChoices = [.. (DeviceChoices ?? []).OfType<DeviceChoice>().Where(device => !string.IsNullOrWhiteSpace(device.Key)).DistinctBy(device => device.Key).Take(256)];
        foreach (var device in DeviceChoices)
        {
            device.Name ??= "";
            device.Kind = Enum.IsDefined(device.Kind) ? device.Kind : DeviceKind.Other;
            var label = device.Label?.Trim();
            device.Label = string.IsNullOrEmpty(label) ? null : label.Length > DeviceChoice.MaximumLabel ? label[..DeviceChoice.MaximumLabel] : label;
            static string? Hex(string? color) => AppPresets.NormalizeColor(color) is { Length: > 0 } valid ? valid : null;
            device.Color = Hex(device.Color); device.ChargeColor = Hex(device.ChargeColor); device.WarningColor = Hex(device.WarningColor); device.CriticalColor = Hex(device.CriticalColor);
        }
        DeviceLowPercent = DeviceThresholds.LowChoices.Contains(DeviceLowPercent) ? DeviceLowPercent : DeviceThresholds.DefaultLowPercent;
        // Getting low starts above low: a warning at or under the low threshold takes the next choice above it.
        DeviceWarningPercent = DeviceThresholds.WarningChoices.Contains(DeviceWarningPercent) ? DeviceWarningPercent : DeviceThresholds.DefaultWarningPercent;
        if (DeviceWarningPercent <= DeviceLowPercent) DeviceWarningPercent = DeviceThresholds.WarningChoices.First(percent => percent > DeviceLowPercent);
    }

    private void NormalizeAgendaOptions()
    {
        AgendaWidth = double.IsFinite(AgendaWidth) ? Math.Clamp(AgendaWidth, DeckPages.MinWidth, DeckPages.MaxWidth) : 760;
        AgendaHeight = double.IsFinite(AgendaHeight) ? Math.Clamp(AgendaHeight, DeckPages.MinHeight, DeckPages.MaxHeight) : 330;
        if (!Enum.IsDefined(AgendaView)) AgendaView = AgendaView.Events;
        if (!Enum.IsDefined(AgendaStripMode)) AgendaStripMode = AgendaStripMode.Auto;
        if (!Enum.IsDefined(AgendaStripEventForm)) AgendaStripEventForm = AgendaStripEventForm.Title;
        if (!Enum.IsDefined(AgendaStripTodoForm)) AgendaStripTodoForm = AgendaStripTodoForm.Count;
        if (!Enum.IsDefined(AgendaWeekStart)) AgendaWeekStart = AgendaWeekStart.Monday;
        if (!AgendaPreferences.EventLengths.Contains(AgendaEventMinutes)) AgendaEventMinutes = AgendaPreferences.DefaultEventLength;
        // A reminder out of range for its kind of event is none, as an event's own is (AgendaPreferences.Normalize).
        AgendaRemindTimed = AgendaPreferences.Normalize(AgendaRemindTimed, false);
        AgendaRemindAllDay = AgendaPreferences.Normalize(AgendaRemindAllDay, true);
        if (!AgendaPreferences.SnoozeChoices.Contains(AgendaSnoozeMinutes)) AgendaSnoozeMinutes = AgendaPreferences.DefaultSnooze;
        if (!Enum.IsDefined(AgendaLeftTodos)) AgendaLeftTodos = AgendaLeftTodos.Ask;
        if (!Enum.IsDefined(AgendaDoneTodos)) AgendaDoneTodos = AgendaDoneTodos.Stay;
    }

    private void NormalizeShelfOptions()
    {
        ClipboardWidth = double.IsFinite(ClipboardWidth) ? Math.Clamp(ClipboardWidth, DeckPages.MinWidth, DeckPages.MaxWidth) : ShelfSizes.Default.Width;
        ClipboardHeight = double.IsFinite(ClipboardHeight) ? Math.Clamp(ClipboardHeight, DeckPages.MinHeight, DeckPages.MaxHeight) : ShelfSizes.Default.Height;
        if (!Enum.IsDefined(TransferDragOut)) TransferDragOut = TransferDragOut.Copy;
        if (!Enum.IsDefined(ShelfShown)) ShelfShown = ShelfShown.Both;
        if (!Enum.IsDefined(ShelfArrangement)) ShelfArrangement = ShelfArrangement.Split;
        if (!Enum.IsDefined(ShelfClipView)) ShelfClipView = ClipView.Single;
        if (!Enum.IsDefined(ShelfFileView)) ShelfFileView = FileView.Two;
        ShelfFileShare = ShelfColumnPreference.Clamp(Math.Round(ShelfFileShare, 1), ShelfFileView);
        if (!Enum.IsDefined(ClipboardKeepFor)) ClipboardKeepFor = HistoryLength.Month;
        // Earlier files store executable paths and bare process names interchangeably.
        static bool IsPath(string entry) => entry.Contains('\\') || entry.Contains('/');
        static string Name(string entry)
        {
            var name = IsPath(entry) ? Path.GetFileName(entry) : entry;
            return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        }
        ClipboardExcluded = [.. (ClipboardExcluded ?? []).Select(entry => (entry ?? "").Trim())
            .Select(entry => IsPath(entry) ? entry : Name(entry)).Where(entry => Name(entry).Length > 0)
            .DistinctBy(Name, StringComparer.OrdinalIgnoreCase)];
    }

    private void NormalizeWeatherOptions()
    {
        WeatherWidth = double.IsFinite(WeatherWidth) ? Math.Clamp(WeatherWidth, DeckPages.MinWidth, DeckPages.MaxWidth) : 760;
        WeatherHeight = double.IsFinite(WeatherHeight) ? Math.Clamp(WeatherHeight, DeckPages.MinHeight, DeckPages.MaxHeight) : 350;
        // 过滤空白城市时保留原索引：选中项若被删掉就回退到自动定位（-1），不能被后面一座城顶替。
        int selectedBefore = WeatherSelected;
        var kept = new List<(int Original, City City)>();
        var cities = WeatherCities ?? [];
        for (int i = 0; i < cities.Count; i++)
        {
            var city = cities[i];
            if (city is null || string.IsNullOrWhiteSpace(city.Name)) continue;
            kept.Add((i, city with { Name = city.Name.Trim(), LocationId = (city.LocationId ?? "").Trim() }));
        }
        WeatherCities = kept.Take(MaxWeatherCities).Select(entry => entry.City).ToList();
        int selectedAt = selectedBefore >= 0 ? kept.FindIndex(entry => entry.Original == selectedBefore) : -1;
        // 被过滤或超限截断的选中项回退到自动定位，绝不滑到相邻城市。
        WeatherSelected = selectedAt >= 0 && selectedAt < WeatherCities.Count ? selectedAt : -1;
        Weather ??= new(); Weather.Normalize();
        // Without the current location the page shows a saved city: the first one when none is chosen.
        if (!Weather.UseLocation && WeatherSelected < 0 && WeatherCities.Count > 0) WeatherSelected = 0;
    }

    private void NormalizeClockOptions()
    {
        if (!Enum.IsDefined(ClockStyle)) ClockStyle = ClockStyle.Minimal;
        if (!Enum.IsDefined(ClockColor)) ClockColor = ClockColor.White;
        if (!Enum.IsDefined(ClockDatePosition)) ClockDatePosition = ClockDatePosition.Right;
        if (!Enum.IsDefined(ClockDateFormat)) ClockDateFormat = ClockDateFormat.MonthDaySlash;
        if (!Enum.IsDefined(ClockWeekday)) ClockWeekday = ClockWeekday.After;
        ClockCustomColor = AppPresets.NormalizeColor(ClockCustomColor) is { Length: > 0 } custom ? custom : ClockColors.DefaultCustom;
        var stops = (ClockGradient ?? []).Select(AppPresets.NormalizeColor).ToList();
        ClockGradient = stops.Count == 3 && stops.All(stop => stop.Length > 0) ? stops : [.. ClockColors.Sunset];
    }

    private void NormalizeNoticesOptions()
    {
        NoticeWslDistros = (NoticeWslDistros ?? []).Where(name => name is not null).Select(name => name.Trim()).Where(WslDistribution.ValidName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        NoticeStaySeconds = Math.Clamp(NoticeStaySeconds, MinNoticeStay, MaxNoticeStay);
        NoticeStyles ??= new();
        NoticeStyles.Normalize();
        NoticeSoundVolume = Math.Clamp(NoticeSoundVolume, 0, 100);
        NoticeHistoryHours = Math.Clamp(NoticeHistoryHours, 1, 24 * 30);
        NoticesWidth = double.IsFinite(NoticesWidth) ? Math.Clamp(NoticesWidth, 440, 1200) : 460;
        NoticesHeight = double.IsFinite(NoticesHeight) ? Math.Clamp(NoticesHeight, 140, 400) : 280;
        NoticeApps = (NoticeApps ?? []).Where(rule => rule is not null && !string.IsNullOrWhiteSpace(rule.Key)).DistinctBy(rule => rule.Key).Take(500).ToList();
        if (!NoticeAppsListed)
        {
            foreach (var listed in DefaultNoticeApps()) if (NoticeRule(listed.Key) is null) NoticeApps.Add(listed);
            NoticeAppsListed = true;
        }
        foreach (var rule in NoticeApps)
        {
            rule.Name = (rule.Name ?? "").Trim();
            rule.AccentColor = AppPresets.NormalizeColor(rule.AccentColor);
            // The levels are fixed: a level chosen before only says whether the notices show on the island.
            rule.Level = rule.Level == NoticeLevel.Silent ? NoticeLevel.Silent : NoticeLevel.Auto;
            rule.Styles?.Normalize();
            // Looks put aside are only kept while the general ones are followed.
            if (rule.Styles is not null) rule.SavedStyles = null;
            rule.SavedStyles?.Normalize();
        }
        if (!NoticeClockUnlisted)
        {
            NoticeApps.RemoveAll(rule => rule.Key == OldDefaultClock && rule.Enabled && rule.Level == NoticeLevel.Auto && rule.Styles is null && rule.AccentColor == "");
            NoticeClockUnlisted = true;
        }
        SetHotkey(HotkeyKind.Notices, NoticeHotkey);
    }
}
