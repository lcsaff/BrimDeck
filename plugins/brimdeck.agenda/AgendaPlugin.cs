using BrimDeck.DesktopContracts;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.PluginContracts;
using System.Text.Json.Nodes;
using System.Windows.Threading;

namespace BrimDeck.Agenda;

public sealed partial class AgendaPlugin : IOfficialPlugin, IDesktopSettingsValidator, ICompactVisibility, IDesktopBinding, IAgendaDesktop, IDesktopViewFactory, IDesktopSettingsReset, IDisposable
{
    void IDesktopSettingsValidator.Validate(BrimDeck.Core.DeckSettings settings)
    {
        settings.AgendaWidth = double.IsFinite(settings.AgendaWidth) ? Math.Clamp(settings.AgendaWidth, DeckPages.MinWidth, DeckPages.MaxWidth) : 760;
        settings.AgendaHeight = double.IsFinite(settings.AgendaHeight) ? Math.Clamp(settings.AgendaHeight, DeckPages.MinHeight, DeckPages.MaxHeight) : 330;
        if (!Enum.IsDefined(settings.AgendaView)) settings.AgendaView = AgendaView.Events;
        if (!Enum.IsDefined(settings.AgendaStripMode)) settings.AgendaStripMode = AgendaStripMode.Auto;
        if (!Enum.IsDefined(settings.AgendaStripEventForm)) settings.AgendaStripEventForm = AgendaStripEventForm.Title;
        if (!Enum.IsDefined(settings.AgendaStripTodoForm)) settings.AgendaStripTodoForm = AgendaStripTodoForm.Count;
        if (!Enum.IsDefined(settings.AgendaWeekStart)) settings.AgendaWeekStart = AgendaWeekStart.Monday;
        if (!AgendaPreferences.EventLengths.Contains(settings.AgendaEventMinutes)) settings.AgendaEventMinutes = AgendaPreferences.DefaultEventLength;
        // A reminder out of range for its kind of event is none, as an event's own is (AgendaPreferences.Normalize).
        settings.AgendaRemindTimed = AgendaPreferences.Normalize(settings.AgendaRemindTimed, false);
        settings.AgendaRemindAllDay = AgendaPreferences.Normalize(settings.AgendaRemindAllDay, true);
        if (!AgendaPreferences.SnoozeChoices.Contains(settings.AgendaSnoozeMinutes)) settings.AgendaSnoozeMinutes = AgendaPreferences.DefaultSnooze;
        if (!Enum.IsDefined(settings.AgendaLeftTodos)) settings.AgendaLeftTodos = AgendaLeftTodos.Ask;
        if (!Enum.IsDefined(settings.AgendaDoneTodos)) settings.AgendaDoneTodos = AgendaDoneTodos.Stay;
    }

    public bool IsVisible(string contributionId, BrimDeck.Core.DeckSettings settings, BrimDeck.Core.CompactStyle style) =>
        settings.ShowsAgenda(style);

    private static AgendaEnvironment? _environment;
    private IPluginContext? _context;
    private IDesktopPlatform? _desktop;
    private readonly HashSet<IPlannerPage> _pages = [];
    internal static IPanelPresentation Presentation => _environment?.Presentation ?? throw new InvalidOperationException("Planner presentation is unavailable.");
    internal static BrimDeck.Core.DeckSettings Habits => _environment!.Settings();
    private AgendaCenter? _center;
    private bool _settingsCanNotify;
    private bool _pageCodeScheduled;
    private (PlannerPage Page, IAgendaViewHost Host, DateTime Day)? _preparedPage;

    public IAgendaData? Data => _center;
    public void Attach(IDesktopPlatform desktop)
    {
        _desktop=desktop;
        INoticesDesktop? Notices() => desktop.Provider<INoticesDesktop>();
        Bind(new(desktop.DataDirectory, desktop.Dispatcher, () => desktop.Settings,
            () => Notices()?.Enabled == true, input => Notices()?.Post(input), notice => Notices()?.Delete(notice))
        { Presentation = desktop.Presentation, ViewHost = profile => new AgendaViewHost(desktop, profile, _center!) });
    }

    void IDesktopBinding.Changed(DesktopChange change)
    {
        if (change == DesktopChange.Settings) _center?.ApplySettings();
        bool canNotify = _center?.CanNotify == true;
        if (canNotify == _settingsCanNotify) return;
        _settingsCanNotify = canNotify;
        _context?.Publish("brimdeck.agenda.settings", new JsonObject { ["canNotify"] = canNotify });
    }

    public void Activate(IPluginContext context)
    {
        _context = context;
        context.Register(new("brimdeck.agenda.page", ContributionKind.Page, "日程", "Planner"));
        context.Register(new("brimdeck.agenda.compact", ContributionKind.Compact, "计划", "Planner"));
        context.Register(new("brimdeck.agenda.settings", ContributionKind.Settings, "日程与待办", "Events and to-dos"));
        context.Register(new("brimdeck.agenda.background", ContributionKind.Background, "日程提醒", "Event reminders"));
    }

    public IAgendaData Bind(AgendaEnvironment environment)
    {
        _environment = environment;
        var settings = environment.Settings();
        if (!_pageCodeScheduled && _context is { } context && settings.AgendaPage &&
            settings.MemoryMode != MemoryMode.Saver &&
            (settings.MemoryMode == MemoryMode.Smooth || settings.PageOrder.FirstOrDefault() == DeckPage.Agenda ||
                settings.LastPage == DeckPage.Agenda || DeckPages.Opening(settings.DefaultPage) == DeckPage.Agenda))
        {
            _pageCodeScheduled = true;
            var stop = context.Lifetime;
            var preparation = environment.Dispatcher.InvokeAsync(() =>
            {
                if (_pages.Count != 0 || environment.ViewHost?.Invoke(settings.CurrentProfile.ToString()) is not { } host) return;
                var page = new PlannerPage(host);
                double width = host.PanelSettings.AgendaWidth, height = host.PanelSettings.AgendaHeight;
                page.Render(width, Math.Max(1, width - 24), Math.Max(1, height - 45));
                page.Measure(new System.Windows.Size(width, height));
                _preparedPage = (page, host, DateTime.Today);
            }, DispatcherPriority.ApplicationIdle, stop).Task;
            context.Track(preparation);
        }
        return _center ??= new AgendaCenter(environment);
    }
    public IPlannerPage CreatePage(IAgendaViewHost host)
    {
        var prepared = _preparedPage;
        _preparedPage = null;
        var page = prepared is { } saved && saved.Day == DateTime.Today &&
            ReferenceEquals(saved.Host.PanelSettings, host.PanelSettings) && ReferenceEquals(saved.Host.Look, host.Look) &&
            ReferenceEquals(saved.Host.AgendaData, host.AgendaData) ? saved.Page : new PlannerPage(host);
        _pages.Add(page);
        page.Element.Unloaded += (_, _) => { page.Closed(); _pages.Remove(page); };
        return page;
    }
    public AgendaStripVisual Row(AgendaStripContent content, IReadOnlyList<AgendaStripKind> shown, DateTime now,
        AgendaStripEventForm eventForm, AgendaStripTodoForm todoForm, int level, double slot, double scale,
        double dpi, IPanelPalette look, string? rested = null, bool inkFade = false) =>
        AgendaStripView.Row(content, shown, now, eventForm, todoForm, level, slot, scale, dpi, look, rested, inkFade);
    public AgendaStripVisual Column(AgendaStripContent content, IReadOnlyList<AgendaStripKind> shown, DateTime now,
        double width, double scale, double dpi, IPanelPalette look) => AgendaStripView.Column(content, shown, now, width, scale, dpi, look);

    public void Dispose()
    {
        foreach (var page in _pages.ToArray()) page.Closed();
        _pages.Clear();
        _preparedPage = null;
        _center?.Dispose();
        _environment = null;
        _context = null;
    }
}
