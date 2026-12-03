using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Agents;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginHost;
using Fonts = BrimDeck.Fonts;

// Resolve the verified packages that the running host uses, without compiling retired presenters.
internal sealed class PackageVisuals : IDisposable
{
    private readonly DirectoryInfo _temporary = Directory.CreateTempSubdirectory("BrimDeck-visual-packages-");
    private readonly PluginRuntime _runtime;
    private readonly Type _marks;
    private readonly IShelfWorkspace _shelf;
    private readonly IAgendaDesktop _agenda;
    private readonly Type _usage;
    private readonly DeckSettings _settings = new() { ClipboardRecord = false, ClipboardKeepHistory = false, Animations = false };

    internal PackageVisuals()
    {
        var packages = OfficialPackages.Discover(AppContext.BaseDirectory, typeof(App).Assembly);
        _runtime = new PluginRuntime(ApplicationVersion.Parse(typeof(App).Assembly.GetName().Version?.ToString()), new NoSettings());
        try
        {
            _runtime.Load(packages.Plugins.Where(p => p.Manifest.Id is "brimdeck.clock" or "brimdeck.music" or "brimdeck.notices" or "brimdeck.shelf" or "brimdeck.agenda" or "brimdeck.usage" or "brimdeck.agent"));
            if (packages.Errors.Count > 0) throw new InvalidOperationException(string.Join("; ", packages.Errors.Select(pair => pair.Key + ": " + pair.Value)));
            if (_runtime.Plugins.Any(plugin => plugin.Status != PluginStatus.Active))
                throw new InvalidOperationException(string.Join("; ", _runtime.Plugins.Select(plugin => $"{plugin.Id}: {plugin.Status}: {plugin.Error}")));
            var music = _runtime.GetProvider<IMusicDesktop>("brimdeck.music.sessions")
                ?? throw new InvalidOperationException("The verified music package is required.");
            music.Bind(new(Dispatcher.CurrentDispatcher, _temporary.FullName, () => _settings));
            var shelf = _runtime.GetProvider<IShelfDesktop>() ?? throw new InvalidOperationException("The verified shelf package is required.");
            _shelf = shelf.Bind(new(_temporary.FullName, Dispatcher.CurrentDispatcher, () => _settings, () => new NoClipboard(), () => false, false));
            var notices = _runtime.GetProvider<IDesktopViewFactory>("brimdeck.notices.compact")
                ?? throw new InvalidOperationException("The verified notices package is required.");
            _agenda = _runtime.GetProvider<IAgendaDesktop>() ?? throw new InvalidOperationException("The verified agenda package is required.");
            _agenda.Bind(new(_temporary.FullName, Dispatcher.CurrentDispatcher, () => _settings, () => false, _ => { }, _ => { })
            { Presentation = new PanelPresentation() });
            _usage = (_runtime.GetProvider<IDesktopViewFactory>("brimdeck.usage.compact") ?? throw new InvalidOperationException("The verified usage package is required.")).GetType();
            var agent = _runtime.GetProvider<IAgentDesktop>() ?? throw new InvalidOperationException("The verified agent package is required.");
            var now = DateTimeOffset.UtcNow;
            agent.Restore([new AgentSession("codex", "Codex 智能体", "compact-line", AgentState.Working, "BrimDeck", "晴天 Jay 2003", "", now, now)]);
            _marks = notices.GetType().Assembly.GetType("BrimDeck.Notices.NoticeCompactStacks", throwOnError: true)!;
        }
        catch
        {
            try { _runtime.Dispose(); }
            finally { _temporary.Delete(true); }
            throw;
        }
    }

    internal FrameworkElement Create(string id, DeckSettings settings, double scale, DateTime? time = null)
    {
        var look = PanelTheme.Main;
        var factory = _runtime.GetProvider<IDesktopViewFactory>(id) ?? throw new InvalidOperationException("Missing view factory: " + id);
        var request = new DesktopViewRequest(PluginSettings.Read(settings, id[..id.LastIndexOf('.')], settings.CurrentProfile),
            scale, look.Current, look.HighContrast, null, look.Readable, Fonts.Panel, Fonts.Bundled, time);
        return factory.CreateView(id, request) ?? throw new InvalidOperationException("Missing package view: " + id);
    }

    internal AgendaStripVisual AgendaRow(AgendaStripContent content, IReadOnlyList<AgendaStripKind> shown, DateTime now,
        AgendaStripEventForm eventForm, AgendaStripTodoForm todoForm, int level, double slot, double scale, double dpi) =>
        _agenda.Row(content, shown, now, eventForm, todoForm, level, slot, scale, dpi, PanelTheme.Main);

    internal FrameworkElement QuotaRing(double scale, bool letters)
    {
        var settings = _settings.Copy(); settings.QuotaRingLetters = letters;
        var entry = new AppEntry { QuotaSource = ProviderId.Claude, DisplayName = "Claude", ThemeColor = "#E08A4A" };
        var quota = new ProviderSnapshot(ProviderId.Claude) { Quotas = [new Quota("check", 60, null)] };
        var look = PanelTheme.Main;
        var request = new DesktopViewRequest(PluginSettings.Read(settings, "brimdeck.usage", settings.CurrentProfile), scale,
            look.Current, look.HighContrast, null, look.Readable, Fonts.Panel, Fonts.Bundled);
        var build = _usage.GetMethod("CompactRing", BindingFlags.NonPublic | BindingFlags.Static)!;
        // Reader models are private to the verified package's load context. Construct its model, rather than passing the
        // identically named test-side reader model across that boundary.
        var column = PackageValue(new DashboardColumn(entry, quota, quota), build.GetParameters()[0].ParameterType);
        return (FrameworkElement)build.Invoke(null, [column, request, settings])!;
    }

    internal FrameworkElement Lyric(double scale, double width, double height, double size, bool fade)
    {
        var part = MusicPart("brimdeck.music.compact", "MusicMarquee", scale, "晴天 Jay 2003");
        var type = part.GetType(); part.Width = width; part.Height = height;
        type.GetProperty("FontSize")!.SetValue(part, size);
        type.GetProperty("InkFade")!.SetValue(part, fade);
        var karaoke = type.GetMethod("Karaoke")!;
        var parameters = karaoke.GetParameters();
        karaoke.Invoke(part, [PackageValue(new LyricWord[] { new(0, 3), new(1, 4), new(2, 5) }, parameters[0].ParameterType),
            PackageValue(new LyricSweep(4.5, 4, 0), parameters[1].ParameterType)]);
        return part;
    }

    private static object PackageValue(object value, Type type) => JsonSerializer.Deserialize(JsonSerializer.Serialize(value, value.GetType()), type)
        ?? throw new InvalidOperationException("Missing package model: " + type.FullName);

    // Reflection stays in this test adapter and selects the actual package's internal primitives.
    internal T Mark<T>(string method, params object?[] args) => (T)(_marks.GetMethod(method, BindingFlags.Public | BindingFlags.Static)!
        .Invoke(null, args) ?? throw new InvalidOperationException("No mark: " + method));

    internal FrameworkElement Icon(double size, double scale, string name, Color color) =>
        Mark<FrameworkElement>("Icon", null, size, scale, PanelTheme.Main, name, color,
            (Func<string?, string?, double, Color, FrameworkElement>)((text, reference, inner, accent) => NoticeLetter.Plate(text, inner, accent, iconRef: reference)), null);

    internal FrameworkElement FileBadge(int count, double scale, double dpi)
    {
        _shelf.Data.Files.Clear();
        for (int i = 0; i < count; i++) _shelf.Data.Files.Add(new TransferFile { Path = Path.Combine(_temporary.FullName, $"fixture-{i}.txt") });
        var badge = Create("brimdeck.shelf.compact", _settings, scale);
        VisualTreeHelper.SetRootDpi(badge, new DpiScale(dpi, dpi));
        return badge;
    }

    internal FrameworkElement MusicPart(string id, string type, double scale, string? text = null)
    {
        var settings = _settings.Copy();
        settings.MusicText = CompactMusicText.Title; settings.MusicCompactCover = false; settings.EqualizerBars = 4;
        var view = (Panel)Create(id, settings, scale);
        var part = view.Children.OfType<FrameworkElement>().Single(child => child.GetType().Name == type);
        if (part.GetType().Assembly == typeof(App).Assembly) throw new InvalidOperationException("Music part must come from its package.");
        view.Children.Remove(part);
        part.Visibility = Visibility.Visible;
        if (text is not null) { part.GetType().GetProperty("Text")!.SetValue(part, text); part.Width = 60 * scale; }
        return part;
    }

    public void Dispose()
    {
        try { _runtime.Dispose(); }
        finally { _temporary.Delete(true); }
    }

    private sealed class NoSettings : IPluginSettingsStore
    {
        public JsonNode? Read(string pluginId, string? profileId) => null;
        public void Write(string pluginId, string? profileId, JsonNode? value) => throw new NotSupportedException();
    }
    private sealed class NoClipboard : IShelfPlatform
    {
        public bool Put(DataObject data) => throw new NotSupportedException();
        public void Paste(nint target, Action<PasteResult> done) => throw new NotSupportedException();
        public bool ReleaseFileIcons() => false;
        public void Dispose() { }
    }
}
