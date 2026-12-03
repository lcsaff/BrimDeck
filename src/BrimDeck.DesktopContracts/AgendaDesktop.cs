using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Notices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace BrimDeck.DesktopContracts;

public sealed record AgendaEnvironment(string DataDirectory, Dispatcher Dispatcher, Func<DeckSettings> Settings,
    Func<bool> CanNotify, Action<NoticeInput> Post, Action<Notice> Delete)
{
    public IPanelPresentation? Presentation { get; init; }
    public Func<string?, IAgendaViewHost>? ViewHost { get; init; }
}

public interface IAgendaDesktop
{
    IAgendaData? Data { get; }
    IAgendaData Bind(AgendaEnvironment environment);
    IPlannerPage CreatePage(IAgendaViewHost host);
    AgendaStripVisual Row(AgendaStripContent content, IReadOnlyList<AgendaStripKind> shown, DateTime now,
        AgendaStripEventForm eventForm, AgendaStripTodoForm todoForm, int level, double slot, double scale,
        double dpi, IPanelPalette look, string? rested = null, bool inkFade = false);
    AgendaStripVisual Column(AgendaStripContent content, IReadOnlyList<AgendaStripKind> shown, DateTime now,
        double width, double scale, double dpi, IPanelPalette look);
}

public sealed record AgendaStripVisual(Grid Element, IReadOnlyList<(AgendaStripKind Kind, double Left, double Right)> Kinds, IPanelMarquee? Marquee);
public interface IAgendaViewHost
{
    IPanelPalette Look { get; }
    IAgendaData AgendaData { get; }
    DeckSettings PanelSettings { get; }
    void AgendaKeyboard(TextBox box);
    void AgendaBeginTyping(Control box);
    void AgendaEndTyping();
    void AgendaSettingsEdited();
    bool AgendaNoticeKept(string id);
    void AgendaOpenNotice(string id);
    FrameworkElement AgendaSourceIcon(AgendaSource source, double size);
}

public interface IPlannerPage
{
    FrameworkElement Element { get; }
    Func<DateTime> Clock { get; set; }
    void Render(double panelWidth, double width, double height);
    void Show(bool force = false);
    void Reveal(AgendaReveal reveal);
    bool Holds(bool active);
    bool Escape();
    void PressedAt(object? source);
    void Released();
    void Flush();
    void Closed();
}

public interface IAgendaData
{
    IAgendaBook Book { get; }
    AgendaReadState? ReadState { get; }
    string? KeptAs { get; }
    bool SaveFailed { get; }
    string FilePath { get; }
    bool CanNotify { get; }
    TimeSpan SnoozeDelay { get; }
    Func<DateTime> Clock { get; set; }
    event Action? Changed;
    event Action<AgendaReveal>? RevealRequested;
    AgendaReveal? PendingReveal { get; }
    AgendaReveal? TakeReveal();
    AgendaReveal? RevealFor(Notice notice, object? from);
    void Reveal(DateOnly day, AgendaView view, string? itemId = null, object? from = null);
    bool Snooze(Notice notice, TimeSpan delay, DateTime? at = null);
    void ApplySettings();
    void Flush();
}
