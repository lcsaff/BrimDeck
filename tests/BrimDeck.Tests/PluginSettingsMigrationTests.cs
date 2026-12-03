using System.Text.Json.Nodes;
using BrimDeck.Core;

internal static class PluginSettingsMigrationTests
{
    public static void Run(string root, Action<string, bool> check)
    {
        var source = new DirectoryInfo(AppContext.BaseDirectory);
        while (source is not null && !File.Exists(Path.Combine(source.FullName, "BrimDeck.sln"))) source = source.Parent;
        var fixture = Path.Combine(source?.FullName ?? Environment.CurrentDirectory, "docs", "plans", "official-plugins", "fixtures");
        var store = new SettingsStore(Path.Combine(root, "plugin-upgrade"), "1.4.0-beta.1");
        Directory.CreateDirectory(store.DirectoryPath);
        var original = File.ReadAllBytes(Path.Combine(fixture, "settings.json"));
        File.WriteAllBytes(store.FilePath, original);
        var settings = store.Load();
        var file = SettingsMigrations.Parse(File.ReadAllText(store.FilePath));
        check("same-release upgrade writes format and keeps the original file byte for byte",
            (int?)file["SettingsFormat"] == 1 && Directory.GetFiles(store.DirectoryPath, "settings.before-plugins-*.json") is [var backup]
            && File.ReadAllBytes(backup).SequenceEqual(original));
        check("root layout stores contribution IDs and the hover opening strategy",
            (string?)file["ContributionLayout"]?["PageOrder"]?[0] == "brimdeck.weather.page"
            && (string?)file["ContributionLayout"]?["NotchOrder"]?[0] == "brimdeck.clock.compact"
            && (string?)file["ContributionLayout"]?["DefaultPage"] == "hover");
        var sideId = settings.Profiles.Single(profile => profile.Name == "Side").Id;
        var sideValues = file["Profiles"]!.AsArray().Single(node => (string?)node?["Name"] == "Side")!["Values"]!;
        check("plugin properties preserve global weather selection, per-profile visibility and sizes",
            (int?)file["PluginGlobals"]?["brimdeck.weather"]?["WeatherSelected"] == 1
            && (double?)file["PluginValues"]?["brimdeck.weather"]?["page.width"] == 832
            && (double?)sideValues["PluginValues"]?["brimdeck.weather"]?["page.width"] == 608
            && (bool?)sideValues["PluginValues"]?["brimdeck.weather"]?["page.visible"] == false
            && sideValues["PluginGlobals"] is null && file["WeatherCities"] is null);
        var upgraded = File.ReadAllBytes(store.FilePath);
        var restarted = new SettingsStore(store.DirectoryPath, "1.4.0-alpha.2").Load();
        check("second start keeps the migrated file intact", File.ReadAllBytes(store.FilePath).SequenceEqual(upgraded)
            && Directory.GetFiles(store.DirectoryPath, "settings.before-plugins-*.json").Length == 1);
        ClockOverrides(root, check);
        using var stream = File.OpenRead(Path.Combine(fixture, "profiles.brimbackup"));
        var imported = ConfigBackup.Read(stream, new Version(1, 4, 0)).Settings;
        foreach (var (name, loaded) in new[] { ("upgrade", settings), ("restart", restarted), ("import", imported) })
        {
            var side = Profiles.For(loaded, sideId);
            check(name + " preserves both display profiles and their old behavior",
                loaded.DisplayMonitors.Count == 2 && loaded.DisplayMonitors[1].Profile == sideId
                && loaded.Weather.Source == "hefeng" && side.WeatherCities[side.WeatherSelected].Name == "Paris"
                && loaded.WeatherPage && !side.WeatherPage && loaded.ClockSeconds && !side.ClockSeconds
                && loaded.PageOrder[0] == DeckPage.Weather && side.PageOrder[0] == DeckPage.Music
                && loaded.WeatherWidth == 832 && side.WeatherWidth == 608 && side.DefaultPage == DefaultDeckPage.Last
                && loaded.NotchOrder[0] == CompactPart.Clock && side.NotchOrder[0] == CompactPart.Weather);
        }

        settings.PluginGlobals["brimdeck.weather"]!["WeatherSelected"] = 0;
        check("the canonical package bag is the source for both the typed and plugin views",
            settings.WeatherSelected == 0 && (int?)PluginSettings.Read(settings, "brimdeck.weather", null)["WeatherSelected"] == 0);
        settings.WeatherSelected = 1;
        var weather = PluginSettings.Read(settings, "brimdeck.weather", null);
        weather["WeatherSelected"] = 0;
        check("reading plugin settings leaves stored data detached", settings.WeatherSelected == 1);
        PluginSettings.Write(settings, "brimdeck.weather", null, weather);
        var current = settings.CurrentProfile;
        var activeWeather = PluginSettings.Read(settings, "brimdeck.weather", current);
        activeWeather["page.width"] = 900;
        PluginSettings.Write(settings, "brimdeck.weather", current, activeWeather);
        check("plugin edits immediately reach the existing settings view", settings.WeatherWidth == 900 && settings.WeatherSelected == 0);
        settings.WeatherWidth = 915;
        check("existing settings edits immediately reach the plugin", (double?)PluginSettings.Read(settings, "brimdeck.weather", current)["page.width"] == 915);
        PluginSettings.Write(settings, "test.absent", null, new JsonObject { ["secretRef"] = "fixture" });
        PluginSettings.Write(settings, "test.absent", sideId, new JsonObject { ["page.caption"] = "Side only" });
        settings.SetPluginEnabled("brimdeck.weather", false);
        var switched = Profiles.Switch(settings, sideId);
        check("a profile switch keeps enabled state and global data, with its own local data",
            !switched.IsPluginEnabled("brimdeck.weather") && switched.WeatherSelected == 0 && switched.WeatherWidth == 608
            && (string?)PluginSettings.Read(switched, "test.absent", sideId)["page.caption"] == "Side only"
            && PluginSettings.Read(switched, "test.absent", current).Count == 0);
        store.Save(switched);
        var reread = store.Load();
        check("absent plugin data survives saving, and disabling keeps the view preferences",
            !reread.IsPluginEnabled("brimdeck.weather") && !reread.WeatherPage && Profiles.For(reread, current).WeatherPage
            && (string?)PluginSettings.Read(reread, "test.absent", null)["secretRef"] == "fixture"
            && (string?)PluginSettings.Read(reread, "test.absent", sideId)["page.caption"] == "Side only");
        var foreign = SettingsMigrations.Parse(File.ReadAllText(store.FilePath));
        var layout = foreign["ContributionLayout"]!.AsObject();
        layout["PageOrder"]!.AsArray().Insert(1, "test.absent.page");
        layout["DefaultPage"] = "test.absent.page";
        file = SettingsMigrations.Parse(store.Serialize(SettingsMigrations.Read(foreign, new Version(1, 4, 0), out _)));
        check("a missing page keeps its slot and default-page selection",
            (string?)file["ContributionLayout"]?["PageOrder"]?[1] == "test.absent.page"
            && (string?)file["ContributionLayout"]?["DefaultPage"] == "test.absent.page");
        PluginSettings.Reset(reread, "brimdeck.weather");
        store.Save(reread);
        var cleared = store.Load();
        check("saving cleared data preserves other plugins and both profiles' old page geometry",
            !cleared.IsPluginEnabled("brimdeck.weather") && cleared.Weather.Source == new DeckSettings().Weather.Source &&
            cleared.WeatherCities.SequenceEqual(new DeckSettings().WeatherCities) && cleared.WeatherWidth == 608 &&
            Profiles.For(cleared, current).WeatherWidth == 915 &&
            (string?)PluginSettings.Read(cleared, "test.absent", null)["secretRef"] == "fixture" &&
            (string?)PluginSettings.Read(cleared, "test.absent", sideId)["page.caption"] == "Side only");
        var freshStore = new SettingsStore(Path.Combine(root, "empty-core"));
        var fresh = freshStore.Load();
        var beforeTheme = PluginSettings.Read(fresh, "brimdeck.clock", fresh.CurrentProfile);
        var dark = PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
        var light = PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Light)!);
        PanelThemes.SwitchTheme(fresh, PanelThemes.Dark, dark, PanelThemes.Light, light);
        check("an empty host changes themes without creating clock or usage preferences",
            fresh.PanelTheme == PanelThemes.Light && fresh.ThemeChoices.Count == 0 &&
            JsonNode.DeepEquals(beforeTheme, PluginSettings.Read(fresh, "brimdeck.clock", fresh.CurrentProfile)) &&
            !fresh.PluginGlobals.ContainsKey("brimdeck.usage"));
        var themeFile = SettingsMigrations.Parse(freshStore.Serialize(fresh));
        var futureChoice = new JsonObject { ["ClockGradient"] = new JsonObject { ["Swatches"] = 3 }, ["Apps"] = "future", ["another.plugin"] = 9 };
        themeFile["ThemeChoices"] = new JsonObject { ["dark"] = futureChoice.DeepClone(), ["light"] = futureChoice.DeepClone() };
        var themeCopy = SettingsMigrations.Read(themeFile, new Version(1, 4, 0), out _).Copy();
        PanelThemes.SwitchTheme(themeCopy, PanelThemes.Light, light, PanelThemes.Dark, dark);
        var duplicate = Profiles.Duplicate(themeCopy, themeCopy.CurrentProfile, "Other theme");
        duplicate.Values!["PanelTheme"] = PanelThemes.Light;
        themeCopy.Profiles.Add(duplicate);
        var switchedTheme = Profiles.Switch(themeCopy, duplicate.Id);
        var savedTheme = SettingsMigrations.Parse(freshStore.Serialize(switchedTheme));
        check("switching themes and profiles in an empty host preserves unknown theme preferences verbatim",
            switchedTheme.CurrentProfile == duplicate.Id && switchedTheme.PanelTheme == PanelThemes.Light &&
            JsonNode.DeepEquals(savedTheme["ThemeChoices"], themeFile["ThemeChoices"]) &&
            savedTheme["PluginGlobals"] is JsonObject { Count: 0 } && savedTheme["PluginValues"] is JsonObject { Count: 0 });
        var importedWeather = SettingsMigrations.Read("""{"AppVersion":"1.3.3","WeatherWidth":700}""", new Version(1, 4, 0), out _);
        check("upgrading a legacy weather field does not initialize unrelated shelf settings",
            importedWeather.WeatherWidth == 700 && !importedWeather.PluginGlobals.ContainsKey("brimdeck.shelf") &&
            !importedWeather.PluginValues.ContainsKey("brimdeck.shelf"));
        check("reading a missing page's default width keeps its private configuration absent",
            fresh.WeatherWidth == new DeckSettings().WeatherWidth && !fresh.PluginValues.ContainsKey("brimdeck.weather"));
        check("a new host can normalize, copy and save without creating any official package settings",
            SettingsMigrations.Parse(freshStore.Serialize(fresh.Copy())) is var empty &&
            empty["PluginGlobals"] is JsonObject { Count: 0 } && empty["PluginValues"] is JsonObject { Count: 0 });
        check("saving a fresh settings model directly also keeps every plugin absent",
            SettingsMigrations.Parse(freshStore.Serialize(new DeckSettings())) is var created &&
            created["PluginGlobals"] is JsonObject { Count: 0 } && created["PluginValues"] is JsonObject { Count: 0 });
        var olderBackup = SettingsMigrations.Parse(new SettingsStore(root, "1.3.3").Serialize(settings.Copy()));
        var oldSide = olderBackup["Profiles"]!.AsArray().Single(row => (string?)row?["Name"] == "Side")!["Values"];
        check("a compatibility snapshot keeps old-reader fields in the inactive profile", (double?)oldSide?["WeatherWidth"] == 608);
        var newerPackage = new JsonObject { ["$format"] = 7, ["WeatherSelected"] = "future-city", ["Weather"] = new JsonArray("future-format") };
        var futureSettings = SettingsMigrations.Parse(store.Serialize(cleared));
        futureSettings["PluginGlobals"]!["brimdeck.weather"] = newerPackage.DeepClone();
        var compatible = SettingsMigrations.Read(futureSettings, new Version(1, 4, 0), out _);
        compatible.Language = Loc.English;
        var resaved = SettingsMigrations.Parse(store.Serialize(compatible.Copy()));
        check("normalizing, copying and saving retain a newer package schema verbatim",
            JsonNode.DeepEquals(newerPackage, resaved["PluginGlobals"]?["brimdeck.weather"]));
        file["SettingsFormat"] = 99;
        var future = file.ToJsonString(); File.WriteAllText(store.FilePath, future);
        bool refused = false;
        try { store.Load(); } catch (IOException) { refused = true; }
        check("opening an unknown format preserves the original file", refused && File.ReadAllText(store.FilePath) == future);
    }

    private static void ClockOverrides(string root, Action<string, bool> check)
    {
        var version = new Version(1, 4, 0);
        const string id = "brimdeck.clock";
        const string compact = "brimdeck.clock.compact";
        var path = Path.Combine(root, "clock-overrides");
        Directory.CreateDirectory(path);
        var store = new SettingsStore(path, "1.4.0-alpha.2");
        var legacy = SettingsMigrations.Read("""{"NotchClock":true,"CapsuleClock":false}""", version, out _);
        check("legacy clock fields retain separate visibility", legacy.NotchClock && !legacy.CapsuleClock);

        var side = Profiles.Duplicate(legacy, legacy.CurrentProfile, "Side");
        legacy.Profiles.Add(side);
        legacy.SetPluginEnabled(id, false);
        foreach (var (name, values, general, expectedNotch, expectedCapsule) in new[]
        {
            ("conflict", """{"notch.visible":false,"capsule.visible":true,"future":31}""", (bool?)null, false, true),
            ("partial", """{"notch.visible":false,"future":31}""", (bool?)true, false, true),
            ("fallback", """{"capsule.visible":false,"future":31}""", (bool?)null, true, false)
        })
        {
            var snapshot = SettingsMigrations.Parse(store.Serialize(legacy));
            var bag = snapshot["PluginValues"]![id]!.AsObject();
            if (general is { } value) bag["compact.visible"] = value;
            bag["future"] = "clock preference";
            var layout = snapshot["ContributionLayout"]!.AsObject();
            layout["Views"] = new JsonObject { [compact] = JsonNode.Parse(values) };
            var inactive = snapshot["Profiles"]!.AsArray().Single(row => (string?)row!["Name"] == "Side")!["Values"]!;
            inactive["ContributionLayout"]!["Views"] = new JsonObject
            {
                [compact] = new JsonObject { ["notch.visible"] = !expectedNotch, ["capsule.visible"] = !expectedCapsule }
            };
            inactive["PluginValues"]!["test.absent"] = new JsonObject { ["future"] = true };

            var original = snapshot.ToJsonString();
            File.WriteAllText(store.FilePath, original);
            if (OperatingSystem.IsWindows() && name == "conflict")
            {
                bool blocked = false;
                using (File.Open(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    try { new SettingsStore(path, "1.4.0-alpha.2").Load(); }
                    catch (IOException) { blocked = true; }
                    check("a locked same-release file keeps its original bytes until migration can be retried",
                        blocked && File.ReadAllText(store.FilePath) == original);
                }
            }
            var loaded = new SettingsStore(path, "1.4.0-alpha.2").Load();
            var current = PluginSettings.Read(loaded, id, loaded.CurrentProfile);
            var stored = Profiles.For(loaded, side.Id);
            check(name + " migrates current and inactive clock values in an empty host",
                loaded.NotchClock == expectedNotch && loaded.CapsuleClock == expectedCapsule &&
                stored.NotchClock != expectedNotch && stored.CapsuleClock != expectedCapsule && !loaded.IsPluginEnabled(id));
            check(name + " consumes only the obsolete visibility keys",
                !current.ContainsKey("compact.visible") && (string?)current["future"] == "clock preference" &&
                JsonNode.DeepEquals(loaded.ContributionLayout["Views"]?[compact], JsonNode.Parse("""{"future":31}""")) &&
                (bool?)PluginSettings.Read(loaded, "test.absent", side.Id)["future"] == true);
            var persisted = File.ReadAllText(store.FilePath);
            var again = new SettingsStore(path, "1.4.0-alpha.2").Load();
            check(name + " backs up the source and writes a stable migration",
                Directory.GetFiles(path, "settings.before-plugins-*.json").Any(file => File.ReadAllText(file) == original) &&
                persisted == File.ReadAllText(store.FilePath) && again.NotchClock == expectedNotch && again.CapsuleClock == expectedCapsule);

            using var backup = new MemoryStream();
            ConfigBackup.Write(backup, new BackupContent(new() { Version = "1.4.0-alpha.2" }, original,
                new Dictionary<string, byte[]>(), null, null));
            backup.Position = 0;
            var imported = ConfigBackup.Read(backup, version).Settings;
            check(name + " backup import uses the same migration", imported.NotchClock == expectedNotch &&
                imported.CapsuleClock == expectedCapsule && Profiles.For(imported, side.Id).NotchClock != expectedNotch);
        }
    }
}
