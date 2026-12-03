using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.PluginContracts;

internal static class BusinessFixtureChecks
{
    // Run against a host rebuilt with the fixture in its official list, then the same host without it.
    internal static int Run(string mode, string data)
    {
        Directory.CreateDirectory(data);
        var store = new SettingsStore(data, "1.4.0");
        if (mode == "install")
        {
            var settings = new DeckSettings
            {
                UsagePage = false, MonitorPage = false, MusicPage = false, ClipboardPage = false,
                DevicesPage = false, WeatherPage = false, AgendaPage = false, NoticesPage = false,
                NoticeIsland = false, NotchClock = false, NotchMusic = false, NotchEqualizer = false,
                NotchSummary = false, NotchWeather = false, ShowTrayIcon = false, Language = Loc.English
            };
            settings.Normalize();
            settings.ContributionLayout[nameof(settings.PageOrder)] = new JsonArray("counter.page", "brimdeck.usage.page");
            store.Save(settings);
        }
        var app = new App(data, AppContext.BaseDirectory, Guid.NewGuid().ToString("N"));
        app.InitializeComponent();
        Exception? failure = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        using var stop = timeout.Token.Register(() => app.Dispatcher.InvokeAsync(() => app.Shutdown(2)));
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var runtime = app.Plugins!;
                var deck = app.MainWindow as RegisteredPanelWindow ?? throw new Exception("The registered panel did not open.");
                const string plugin = "brimdeck.counter";
                if (mode == "remove")
                {
                    Check("removed package has no entries", !runtime.Plugins.Any(p => p.Id == plugin) && !app.HasContribution("counter.worker"));
                    Check("empty panel survives removing package", OpenEmpty(deck));
                    Check("missing package retained its profile settings", (string?)PluginSettings.Read(app.Settings, plugin, app.Settings.CurrentProfile)["label"] == "Saved counter label");
                }
                else
                {
                    Check("host verified the acceptance package", runtime.Plugins.Any(p => p.Id == plugin && p.Error == null));
                    await Settle();
                    Check("collapsed counter is rendered", Descendants(deck).OfType<TextBlock>().Any(t => t.Text == "Counter badge" && t.IsVisible));
                    using var probe = new BrimDeck.Native.GlobalHotkeys();
                    Check("Windows registered the contributed gesture", app.PluginHotkeyStatus("counter.hotkey") == HotkeyStatus.Active &&
                        probe.RegisterPlugin("fixture.probe", 7, 0x7A) == HotkeyStatus.InUse);
                    var observer = runtime.GetProvider<IPluginCommands>("counter.inspect")!;
                    async Task<JsonNode> Inspect() => (await observer.ExecuteAsync("counter.inspect", null, default)).Value!;
                    var first = await Inspect();
                    await Settle();
                    var second = await Inspect();
                    Check("hidden page keeps its background worker and reports only visible views",
                        (long)second["ticks"]! > (long)first["ticks"]! && (bool)second["compactVisible"]! && !(bool)second["pageVisible"]!);
                    deck.OpenPageAt(10);
                    Check("shortcut past the last page does nothing", !deck.Expanded);
                    deck.OpenPageAt(0);
                    await Settle();
                    Check("first visible page opens by stable ID", deck.Expanded && Descendants(deck).OfType<TextBlock>().Any(t => t.Text == "Counter page data" && t.IsVisible));
                    Check("per-window visibility follows expansion", (bool)(await Inspect())["pageVisible"]! && !(bool)(await Inspect())["compactVisible"]!);
                    app.ShowPluginSettings("counter.settings");
                    var window = app.Windows.OfType<SettingsWindow>().Single();
                    Button ById(string id) => Descendants(window).OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == id);
                    app.ShowPluginSettings("counter.settings.details");
                    await Settle();
                    Check("a hidden standalone settings page opens by deep link with its own title and editor",
                        Descendants(window).OfType<TextBlock>().Any(text => text.IsVisible && text.Text == "Counter details")
                        && Descendants(window).OfType<TextBox>().Any(box => box.IsVisible && AutomationProperties.GetAutomationId(box) == "counter.details.editor")
                        && !Descendants(window).OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == "counter.settings.details"));
                    var search = Descendants(window).OfType<TextBox>().Single(box => AutomationProperties.GetAutomationId(box) == "settings.search");
                    search.Text = "Counter settings";
                    window.UpdateLayout();
                    ById("settings.search.result.counter.settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Settle();
                    Check("a plugin with no search metadata is searchable by its registered page title",
                        search.Text.Length == 0 && Equals(ById("counter.settings").Tag, "Selected"));
                    var save = ById("counter.save");
                    if (mode == "install")
                    {
                        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check("contributed settings save through the profile store", (string?)PluginSettings.Read(app.Settings, plugin, app.Settings.CurrentProfile)["label"] == "Saved counter label");
                    }
                    else Check("the plugin reads its saved setting after restart", Equals(save.Content, "Saved counter label"));
                    app.ShowPluginManager();
                    await Settle();
                    Check("contributed command is reachable", ById("counter.inspect") != null);
                    ById("settings.appearance").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    window.UpdateLayout();
                    var notch = Descendants(window).OfType<StackPanel>().Single(item => AutomationProperties.GetAutomationId(item) == "settings.appearance.notch");
                    Check("the independent plugin places a control in the original notch settings group", Descendants(notch).Contains(ById("counter.save")));
                    var mounted = ById("counter.save");
                    var publisher = runtime.GetPackageProvider<IOfficialPlugin>(plugin)!;
                    publisher.GetType().GetMethod("PublishLabel")!.Invoke(publisher, ["Published counter label"]);
                    await Settle();
                    window.UpdateLayout();
                    Check("a state publication refreshes a control mounted in a mixed core group",
                        !ReferenceEquals(mounted, ById("counter.save")) && Equals(ById("counter.save").Content, "Published counter label"));
                    var published = ById("counter.save");
                    publisher.GetType().GetMethod("PublishLabel")!.Invoke(publisher, ["Published counter label"]);
                    await Settle();
                    Check("an unchanged publication preserves the mounted editor", ReferenceEquals(published, ById("counter.save")));
                    Check("resetting the host group keeps plugin-owned values", window.ResetCorePage("settings.appearance", true)
                        && (string?)PluginSettings.Read(app.Settings, plugin, app.Settings.CurrentProfile)["label"] == "Saved counter label");
                    deck.SetExpanded(false);
                    var line = app.Settings.Copy();
                    line.Style = CompactStyle.Line;
                    app.UpdateSettings(line);
                    deck.UpdateLayout();
                    bool HasIndicator() => Descendants(deck).OfType<Border>().Any(item => AutomationProperties.GetAutomationId(item) == "counter.indicator" && item.IsVisible);
                    Check("the independent plugin draws on the indicator", HasIndicator());
                    if (mode == "install")
                    {
                        await app.SetPluginEnabled(plugin, false);
                        await Settle();
                        Check("disable removes settings and command entries", !Descendants(window).OfType<Button>().Any(b => AutomationProperties.GetAutomationId(b).StartsWith("counter.")));
                        Check("disable withdraws the indicator drawing while the line stays visible", !HasIndicator() && deck.IsVisible && deck.RenderStyle == CompactStyle.Line);
                        Check("disable removes remaining page and compact entries", OpenEmpty(deck) && !Descendants(deck).OfType<TextBlock>().Any(t => t.Text is "Counter badge" or "Counter page data" && t.IsVisible));
                        Check("disabling releases the registered Windows gesture", probe.RegisterPlugin("fixture.probe", 7, 0x7A) == HotkeyStatus.Active);
                        probe.UnregisterPlugins();
                        var ticks = (long)(await Inspect())["ticks"]!;
                        await Settle();
                        Check("disabled worker releases its timer", (long)(await Inspect())["ticks"]! == ticks);
                        await app.SetPluginEnabled(plugin, true);
                    }
                    var restored = app.Settings.Copy();
                    restored.Style = CompactStyle.Notch;
                    app.UpdateSettings(restored);
                }
                app.ExitApplication();
            }
            catch (Exception ex) { failure = ex; app.Shutdown(1); }
        }, DispatcherPriority.ApplicationIdle);
        int exit = app.Run();
        if (failure != null) Console.Error.WriteLine(failure);
        return exit;

        static async Task Settle() { await Task.Delay(400); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); }
        static bool OpenEmpty(RegisteredPanelWindow deck)
        {
            deck.SetExpanded(true);
            deck.UpdateLayout();
            return Descendants(deck).OfType<TextBlock>().Any(t => t.Text == Loc.T("当前没有可用的展开页", "No expanded pages available") && t.IsVisible);
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        yield return node;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(node, i))) yield return child;
    }

    private static void Check(string label, bool pass)
    {
        if (!pass) throw new Exception(label);
        Console.WriteLine("PASS: " + label);
    }
}
