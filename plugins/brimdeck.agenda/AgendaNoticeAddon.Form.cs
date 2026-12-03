using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Notices;

namespace BrimDeck.Agenda;
using BrimDeck;
using BrimDeck.DesktopContracts;

// The notices page's form for adding a notice to the planner or changing what it added: the strip's pencil (a time read, before it
// is added) and its "修改" (what was added). It opens in the focus column in place of the words and the strip, and its fields are
// the planner's own (AgendaFields), taking the keyboard as the planner does. It stays while the page would draw itself again for a
// tick or a change of data; another notice in front, another page or the panel closing shuts it without saving.
internal sealed partial class AgendaNoticeAddon
{
    private NoticeFormState? _noticeForm;
    // Below this panel height the form takes the column's top as well: the status line and the hero give way to it.
    private const double NoticeFormShortPanel = 300;

    private sealed record NoticeFormState(string NoticeId, NoticeAgendaForm Form, string? EventId, string? TodoId);

    // From the strip's pencil: a new event at the time read, or a to-do once switched. typing false leaves the keyboard where it is
    // (the README renderer, whose window must not take the foreground).
    private void OpenNoticeForm(Notice notice, NoticeAgendaTime time, bool typing = true)
    {
        var moment = time.Moment;
        // A new event: without an end read it lasts, and it reminds, as the settings say.
        var habits = AgendaPlugin.Habits;
        var end = moment.End ?? (moment.AllDay ? moment.Start : AgendaCalendar.NewEventEnd(moment.Start, habits.AgendaEventMinutes));
        ShowNoticeForm(notice, null, null, false, NoticeAgenda.EventTitle(notice, time), moment.Start, end, moment.AllDay, DateOnly.FromDateTime(moment.Start), typing,
            AgendaRepeat.None, habits.AgendaRemind(moment.AllDay));
    }

    // From "修改": the event or the to-do the notice added.
    private void OpenNoticeForm(Notice notice, AgendaEvent? item, AgendaTodo? todo, bool typing = true)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (item is not null) ShowNoticeForm(notice, item.Id, null, false, item.Title, item.Start, item.End, item.AllDay, item.FirstDay, typing, item.Repeat, item.Remind);
        else if (todo is not null)
        {
            var day = todo.Day ?? today;
            var habits = AgendaPlugin.Habits;
            var start = AgendaCalendar.NewEventStart(day, DateTime.Now);
            ShowNoticeForm(notice, null, todo.Id, true, todo.Text, start, AgendaCalendar.NewEventEnd(start, habits.AgendaEventMinutes), false, day, typing, AgendaRepeat.None, habits.AgendaRemind(false));
        }
    }

    // repeat: how the event changed repeats (a series is shown by its first time, and a change applies to every time of it).
    // remind: its reminder, null for none (a new event: the settings', DeckSettings.AgendaRemind).
    private void ShowNoticeForm(Notice notice, string? eventId, string? todoId, bool asTodo, string text, DateTime start, DateTime end, bool allDay, DateOnly day, bool typing,
        AgendaRepeat repeat, int? remind)
    {
        CloseNoticeForm();
        bool existing = eventId is not null || todoId is not null;
        var form = new NoticeAgendaForm(Look, AgendaKeyboard, existing, asTodo) { Today = () => DateOnly.FromDateTime(DateTime.Now) };
        form.Fill(text, start, end, allDay, day, repeat, remind);
        var state = new NoticeFormState(notice.Id, form, eventId, todoId);
        form.Submitted += () => SaveNoticeForm(state);
        form.Cancelled += () => { CloseNoticeForm(); Changed(); };
        _noticeForm = state;
        Changed();
        if (typing) form.FocusText(AgendaBeginTyping);
    }

    private void SaveNoticeForm(NoticeFormState state)
    {
        if (!ReferenceEquals(_noticeForm, state) || state.Form.Value is not { } value) return;
        var notice = _desktop.Provider<INoticesDesktop>()?.Hub.Find(state.NoticeId);
        CloseNoticeForm();
        var book = _data.Book;
        var now = DateTime.Now;
        if (state.EventId is { } eventId && book.FindEvent(eventId) is { } item)
        {
            if (value.Todo) { if (book.EventToTodo(eventId, value.Day) is { } made) book.SetTodoText(made.Id, value.Text); }
            else book.UpdateEvent(eventId, value.Text, value.Start, value.End, value.AllDay, item.Detail, value.Repeat, value.Remind);
        }
        else if (state.TodoId is { } todoId && book.FindTodo(todoId) is not null)
        {
            if (value.Todo) { book.SetTodoText(todoId, value.Text); book.SetTodoDay(todoId, value.Day); }
            else if (book.TodoToEvent(todoId, value.Start, value.End, value.AllDay, repeat: value.Repeat, remind: value.Remind) is { } made)
                book.UpdateEvent(made.Id, value.Text, value.Start, value.End, value.AllDay, null, value.Repeat, value.Remind);
        }
        else if (notice is not null)
        {
            // New, or what it was to change is gone meanwhile (removed on the planner page): added afresh from the notice.
            var source = AgendaSource.From(notice);
            if (value.Todo) book.AddTodo(value.Text, value.Day, now, source: source);
            else book.AddEvent(value.Text, value.Start, value.End, value.AllDay, now, source: source, repeat: value.Repeat, remind: value.Remind);
        }
        Changed();
    }

    // Shuts the form without saving; the keyboard goes back if it was in it.
    private void CloseNoticeForm()
    {
        if (_noticeForm is not { } state) return;
        _noticeForm = null;
        bool typing = state.Form.IsKeyboardFocusWithin;
        state.Form.ClosePopups();
        Detach(state.Form);
        if (typing) AgendaEndTyping();
    }

    // RenderNotices with this notice in front: a form for another one (or none) is shut.
    private void KeepNoticeForm(Notice? focus)
    {
        if (_noticeForm is { } state && state.NoticeId != focus?.Id) CloseNoticeForm();
    }

    // The form in the focus column, in place of the words and the strip; on a short panel the status line and the hero give way.
    // Taller than what is left, it scrolls rather than being cut.
    private FrameworkElement? NoticeFormFor(Notice notice, double panelHeight)
    {
        if (_noticeForm is not { } state || state.NoticeId != notice.Id) return null;
        Detach(state.Form);
        bool short_ = panelHeight < NoticeFormShortPanel;
        state.Form.Margin = new Thickness(0, short_ ? 0 : 10, 0, 0);
        return new ScrollViewer { Content = state.Form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
            PanningMode = PanningMode.VerticalOnly, Background = Brushes.Transparent };
    }

    private static void Detach(FrameworkElement form)
    {
        if (form.Parent is Panel panel) panel.Children.Remove(form);
        else if (form.Parent is ContentControl holder) holder.Content = null;
    }

    // The hero's third line while the form is open: the words' first line, which the form hides (as the design shows it).
    private bool NoticeFormOpen(Notice notice) => _noticeForm?.NoticeId == notice.Id;

    // The panel stays open while a month of the form is open, and while the form is open on the panel that has the keyboard.
    private bool NoticeFormHolds(bool active) => _noticeForm is { } state && (state.Form.PopupOpen || active);

    // Esc closes a month of the form first, then the form, before it closes the panel.
    private bool NoticeFormEscape()
    {
        if (_noticeForm is not { } state) return false;
        if (state.Form.PopupOpen) { state.Form.ClosePopups(); return true; }
        CloseNoticeForm(); Changed();
        return true;
    }

    // A press on the panel outside the form while typing in it: the form stays, the keyboard goes back. A press in the form but not
    // in one of its boxes takes the keyboard from the box and leaves it with the panel, so the form and the panel stay open.
    private void NoticeFormPressedAt(object? source)
    {
        if (_noticeForm is not { } state || !state.Form.IsKeyboardFocusWithin || source is not DependencyObject pressed) return;
        bool inForm = false;
        for (var node = pressed; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is TextBoxBase) return;
            if (ReferenceEquals(node, state.Form)) { inForm = true; break; }
        }
        if (inForm) { Keyboard.ClearFocus(); return; }
        AgendaEndTyping();
        Keyboard.ClearFocus();
    }
}

// The notices page's form. An event takes the planner's own event form (AgendaEventForm, compact): its title, its day and times,
// "全天", how it repeats and the buttons. A to-do takes the same shape: its words, then its day with the buttons. "待办"/"日程" is
// before the title or the words (above them on a narrow column), so it stays in its place when switching; the words and the day go
// along.
